using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Glance.Core;
using OpenCvSharp;

namespace Glance.Tray;

/// <summary>What the setup screen needs from one camera frame (already on the UI thread).</summary>
sealed record ScanFrame(byte[] Pixels, int Width, int Height, int Stride, ScanHint Hint, IReadOnlyList<int> NewTicks, bool PassComplete);

enum ScanHint { NoFace, TooFar, Calibrating, Scanning }

/// <summary>
/// Runs the webcam and face engine on a background thread for setup. Frames are mirrored for display;
/// face geometry is computed on the raw frame and mirrored inside <see cref="EnrollmentTracker"/>.
/// </summary>
sealed class CameraScanner : IDisposable
{
    readonly Dispatcher _ui;
    readonly int _cameraIndex;
    Thread? _thread;
    volatile bool _stop;
    volatile bool _passRequested;
    int _uiBusy;
    EnrollmentTracker? _tracker; // camera thread only
    readonly List<float[]> _completedEmbeddings = new();

    public event Action<ScanFrame>? Frame;
    public event Action<string>? Failed;

    public CameraScanner(Dispatcher ui, int cameraIndex)
    {
        _ui = ui;
        _cameraIndex = cameraIndex;
    }

    /// <summary>Embeddings from every completed pass so far.</summary>
    public IReadOnlyList<float[]> Embeddings { get { lock (_completedEmbeddings) return _completedEmbeddings.ToArray(); } }

    public void Start()
    {
        _stop = false;
        _thread = new Thread(Run) { IsBackground = true, Name = "Glance camera" };
        _thread.Start();
    }

    /// <summary>Starts a new pass: ring empties, neutral pose is re-captured.</summary>
    public void BeginPass() => _passRequested = true;

    void Run()
    {
        FaceEngine engine;
        try { engine = new FaceEngine(Path.Combine(AppContext.BaseDirectory, "models")); }
        catch (Exception e) { Fail("Glance's face models are missing. Reinstall Glance. (" + e.Message + ")"); return; }

        using (engine)
        using (var cap = Open())
        {
            if (cap is null) { Fail("Close other apps that are using the camera, then try again."); return; }
            using var frame = new Mat();
            using var mirrored = new Mat();
            int misses = 0;
            while (!_stop)
            {
                if (!cap.Read(frame) || frame.Empty())
                {
                    if (++misses > 60) { Fail("The camera stopped sending pictures."); return; }
                    Thread.Sleep(15);
                    continue;
                }
                misses = 0;

                if (_passRequested) { _tracker = new EnrollmentTracker(); _passRequested = false; }

                var hint = ScanHint.NoFace;
                IReadOnlyList<int> newTicks = Array.Empty<int>();
                bool complete = false;
                try
                {
                    var faces = engine.Detect(frame);
                    var face = FaceGeometry.SelectPrimaryFace(faces, frame.Width);
                    if (face is null && faces.Count > 0) hint = ScanHint.TooFar;
                    if (face is not null && _tracker is { IsComplete: false } t)
                    {
                        newTicks = t.Add(face.Landmarks, () => engine.Embed(frame, face));
                        hint = t.IsCalibrated ? ScanHint.Scanning : ScanHint.Calibrating;
                        if (t.IsComplete)
                        {
                            complete = true;
                            lock (_completedEmbeddings) _completedEmbeddings.AddRange(t.Embeddings);
                        }
                    }
                    else if (face is not null) hint = ScanHint.Scanning;
                }
                catch (Exception) { /* a bad frame is skipped */ }

                // Drop preview frames while the UI is still drawing the last one, but never drop tick/complete events.
                if (Interlocked.CompareExchange(ref _uiBusy, 1, 0) != 0 && newTicks.Count == 0 && !complete) continue;
                Interlocked.Exchange(ref _uiBusy, 1);
                Cv2.Flip(frame, mirrored, FlipMode.Y);
                int stride = (int)mirrored.Step();
                var pixels = new byte[stride * mirrored.Height];
                Marshal.Copy(mirrored.Data, pixels, 0, pixels.Length);
                var update = new ScanFrame(pixels, mirrored.Width, mirrored.Height, stride, hint, newTicks, complete);
                _ui.BeginInvoke(() =>
                {
                    try { Frame?.Invoke(update); }
                    finally { Interlocked.Exchange(ref _uiBusy, 0); }
                });
            }
        }
    }

    VideoCapture? Open()
    {
        foreach (var api in new[] { VideoCaptureAPIs.MSMF, VideoCaptureAPIs.DSHOW })
        {
            var cap = new VideoCapture(_cameraIndex, api);
            if (cap.IsOpened())
            {
                // HD when the webcam supports it: a face across the room is twice as many pixels as at 640x480.
                // Cameras that can't do it fall back to their nearest mode.
                cap.Set(VideoCaptureProperties.FrameWidth, 1280);
                cap.Set(VideoCaptureProperties.FrameHeight, 720);
                return cap;
            }
            cap.Dispose();
        }
        return null;
    }

    void Fail(string message) => _ui.BeginInvoke(() => Failed?.Invoke(message));

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(2000);
    }
}
