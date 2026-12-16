using System.Drawing;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using CvPoint2f = OpenCvSharp.Point2f;
using CvSize = OpenCvSharp.Size;

namespace Glance.Core;

/// <summary>
/// Face detection (YuNet) and recognition (SFace) on OpenCV. Not thread-safe: one instance per thread.
/// </summary>
public sealed class FaceEngine : IDisposable
{
    public const string DetectorFile = "face_detection_yunet_2023mar.onnx";
    public const string RecognizerFile = "face_recognition_sface_2021dec.onnx";
    const int DetectWidth = 640;

    // ArcFace 112x112 reference positions used by OpenCV's FaceRecognizerSF::alignCrop.
    static readonly CvPoint2f[] Reference =
    {
        new(38.2946f, 51.6963f), new(73.5318f, 51.5014f), new(56.0252f, 71.7366f),
        new(41.5493f, 92.3655f), new(70.7299f, 92.2041f),
    };

    readonly string _detectorPath;
    readonly Net _recognizer;
    FaceDetectorYN? _detector;
    CvSize _detectorSize;

    public FaceEngine(string modelsDir)
    {
        _detectorPath = Path.Combine(modelsDir, DetectorFile);
        var rec = Path.Combine(modelsDir, RecognizerFile);
        if (!File.Exists(_detectorPath) || !File.Exists(rec))
            throw new FileNotFoundException($"Face models missing in {modelsDir}.");
        _recognizer = CvDnn.ReadNetFromOnnx(rec) ?? throw new InvalidOperationException("Could not load SFace.");
    }

    /// <summary>Detects faces; coordinates are in the original frame's pixels.</summary>
    public IReadOnlyList<DetectedFace> Detect(Mat bgr)
    {
        if (bgr.Empty()) return Array.Empty<DetectedFace>();
        double scale = bgr.Width > DetectWidth ? (double)DetectWidth / bgr.Width : 1.0;
        using var small = scale < 1.0 ? bgr.Resize(new CvSize(0, 0), scale, scale, InterpolationFlags.Area) : bgr.Clone();
        var size = new CvSize(small.Width, small.Height);
        if (_detector is null || size != _detectorSize)
        {
            _detector?.Dispose();
            _detector = FaceDetectorYN.Create(_detectorPath, "", size, 0.8f, 0.3f, 50, Backend.OPENCV, Target.CPU);
            _detectorSize = size;
        }

        using var faces = new Mat();
        _detector.Detect(small, faces);
        var result = new List<DetectedFace>(faces.Rows);
        float inv = (float)(1.0 / scale);
        for (int r = 0; r < faces.Rows; r++)
        {
            float V(int c) => faces.At<float>(r, c) * inv;
            PointF P(int c) => new(V(c), V(c + 1));
            result.Add(new DetectedFace(
                new RectangleF(V(0), V(1), V(2), V(3)),
                new Landmarks(P(4), P(6), P(8), P(10), P(12)),
                faces.At<float>(r, 14)));
        }
        return result;
    }

    /// <summary>128-d SFace embedding of an aligned crop of <paramref name="face"/>.</summary>
    public float[] Embed(Mat bgr, DetectedFace face)
    {
        var l = face.Landmarks;
        var src = new[] { l.RightEye, l.LeftEye, l.Nose, l.MouthRight, l.MouthLeft }
            .Select(p => new CvPoint2f(p.X, p.Y)).ToArray();
        using var srcMat = InputArray.Create(src);
        using var dstMat = InputArray.Create(Reference);
        using var m = Cv2.EstimateAffinePartial2D(srcMat, dstMat);
        if (m is null || m.Empty()) throw new InvalidOperationException("Could not align face.");
        using var aligned = new Mat();
        Cv2.WarpAffine(bgr, aligned, m, new CvSize(112, 112));
        using var blob = CvDnn.BlobFromImage(aligned, 1.0, new CvSize(112, 112), new Scalar(0, 0, 0), swapRB: true, crop: false);
        _recognizer.SetInput(blob);
        using var output = _recognizer.Forward();
        var feature = new float[output.Total()];
        using (var flat = output.Reshape(1, 1))
            for (int i = 0; i < feature.Length; i++) feature[i] = flat.At<float>(0, i);
        return feature;
    }

    /// <summary>Passive anti-spoof reading for the face region of this frame (0 real … 1 photo/screen).</summary>
    public float SpoofScore(Mat bgr, DetectedFace face) => AntiSpoof.Score(ExtractSpoofFeatures(bgr, face));

    /// <summary>Texture, glare, colour and moiré cues over the face box. Clamped to the frame.</summary>
    public SpoofFeatures ExtractSpoofFeatures(Mat bgr, DetectedFace face)
    {
        var b = face.Box;
        int x = Math.Clamp((int)b.X, 0, bgr.Width - 1);
        int y = Math.Clamp((int)b.Y, 0, bgr.Height - 1);
        int w = Math.Clamp((int)b.Width, 1, bgr.Width - x);
        int h = Math.Clamp((int)b.Height, 1, bgr.Height - y);
        using var crop = new Mat(bgr, new OpenCvSharp.Rect(x, y, w, h));
        // Work at a fixed size so the numbers don't depend on how close the face is.
        using var norm = crop.Resize(new CvSize(128, 128), interpolation: InterpolationFlags.Area);

        using var gray = norm.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var lap = new Mat();
        Cv2.Laplacian(gray, lap, MatType.CV_64F);
        Cv2.MeanStdDev(lap, out _, out var lapStd, null!);
        float sharpness = (float)(lapStd.Val0 * lapStd.Val0);

        using var hsv = norm.CvtColor(ColorConversionCodes.BGR2HSV);
        var ch = hsv.Split();
        try
        {
            Cv2.MeanStdDev(ch[1], out _, out var satStd, null!);
            // Specular: bright (V high) and washed-out (S low).
            using var bright = ch[2].Threshold(220, 1, ThresholdTypes.Binary);
            using var lowSat = ch[1].Threshold(40, 1, ThresholdTypes.BinaryInv);
            using var glare = bright.Mul(lowSat).ToMat();
            float specularRatio = (float)(Cv2.Sum(glare).Val0 / (128.0 * 128.0));

            // Moiré proxy: energy left after a blur (high-frequency), relative to overall contrast.
            using var blur = gray.GaussianBlur(new CvSize(3, 3), 0);
            using var high = new Mat();
            Cv2.Absdiff(gray, blur, high);
            Cv2.MeanStdDev(high, out var highMean, out _, null!);
            Cv2.MeanStdDev(gray, out _, out var grayStd, null!);
            float screenEnergy = grayStd.Val0 > 1 ? (float)(highMean.Val0 / grayStd.Val0) : 0f;

            return new SpoofFeatures(sharpness, specularRatio, (float)satStd.Val0, screenEnergy);
        }
        finally
        {
            foreach (var c in ch) c.Dispose();
        }
    }

    public void Dispose()
    {
        _detector?.Dispose();
        _recognizer.Dispose();
    }
}
