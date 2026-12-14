using Glance.Core;
using Glance.Core.Auth;
using OpenCvSharp;

namespace Glance.Service;

/// <summary>Webcam + YuNet/SFace. Opens the camera only for the length of one attempt.</summary>
sealed class OpenCvFaceSensor : IFaceSensor
{
    readonly FaceEngine _engine;
    VideoCapture? _capture;
    readonly Mat _frame = new();
    int _failedReads;

    public OpenCvFaceSensor(FaceEngine engine) => _engine = engine;

    public bool TryOpen(int cameraIndex)
    {
        foreach (var api in new[] { VideoCaptureAPIs.MSMF, VideoCaptureAPIs.DSHOW })
        {
            var cap = new VideoCapture(cameraIndex, api);
            if (cap.IsOpened())
            {
                cap.Set(VideoCaptureProperties.FrameWidth, 640);
                cap.Set(VideoCaptureProperties.FrameHeight, 480);
                _capture = cap;
                return true;
            }
            cap.Dispose();
        }
        return false;
    }

    public FaceObservation? Next()
    {
        if (_capture is null) return null;
        if (!_capture.Read(_frame) || _frame.Empty())
        {
            // Tolerate a few dropped frames while the camera warms up.
            return ++_failedReads > 15 ? null : new FaceObservation(null, null);
        }
        _failedReads = 0;
        var face = FaceGeometry.SelectPrimaryFace(_engine.Detect(_frame));
        if (face is null) return new FaceObservation(null, null);
        return new FaceObservation(face, _engine.Embed(_frame, face));
    }

    public void Dispose()
    {
        _capture?.Release();
        _capture?.Dispose();
        _frame.Dispose();
    }
}
