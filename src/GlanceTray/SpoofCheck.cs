using System;
using System.IO;
using System.Linq;
using System.Windows;
using Glance.Core;
using OpenCvSharp;

namespace Glance.Tray;

/// <summary>
/// "GlanceTray.exe --spoofcheck": opens the camera, reads the anti-photo score for a few seconds, and shows
/// the numbers. Run it looking at your own face, then again holding up a photo of yourself, and compare —
/// that's how the anti-photo threshold gets calibrated.
/// </summary>
static class SpoofCheck
{
    public static int Run()
    {
        float cameraIndex = ControlClient.GetSettingsAsync().GetAwaiter().GetResult()?.CameraIndex ?? 0;
        FaceEngine engine;
        try { engine = new FaceEngine(Path.Combine(AppContext.BaseDirectory, "models")); }
        catch (Exception e) { MessageBox.Show("Models missing: " + e.Message, "Glance self-check"); return 1; }

        using (engine)
        {
            using var cap = Open((int)cameraIndex);
            if (cap is null) { MessageBox.Show("Couldn't open the camera.", "Glance self-check"); return 1; }
            using var frame = new Mat();
            var scores = new System.Collections.Generic.List<float>();
            int faces = 0;
            var end = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < end)
            {
                if (!cap.Read(frame) || frame.Empty()) continue;
                var face = FaceGeometry.SelectPrimaryFace(engine.Detect(frame), frame.Width);
                if (face is null) continue;
                faces++;
                try { scores.Add(engine.SpoofScore(frame, face)); } catch { }
            }

            if (scores.Count == 0)
            {
                MessageBox.Show("No face was found. Face the camera and try again.", "Glance self-check");
                return 1;
            }
            scores.Sort();
            float median = scores[scores.Count / 2];
            string verdict = median < 0.6f ? "Looks like a REAL face." : "Looks like a PHOTO / screen.";
            string msg = $"{verdict}\n\nAnti-photo score (0 real … 1 fake):\n" +
                         $"  median {median:0.00}   min {scores[0]:0.00}   max {scores[^1]:0.00}\n" +
                         $"  frames with a face: {faces}\n\n" +
                         "Tip: run this on your face, then on a photo of yourself, and compare the medians.";
            MessageBox.Show(msg, "Glance self-check");
            return 0;
        }
    }

    static VideoCapture? Open(int index)
    {
        foreach (var api in new[] { VideoCaptureAPIs.MSMF, VideoCaptureAPIs.DSHOW })
        {
            var cap = new VideoCapture(index, api);
            if (cap.IsOpened())
            {
                cap.Set(VideoCaptureProperties.FrameWidth, 1280);
                cap.Set(VideoCaptureProperties.FrameHeight, 720);
                return cap;
            }
            cap.Dispose();
        }
        return null;
    }
}
