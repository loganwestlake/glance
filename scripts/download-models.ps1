# Downloads the two face models Glance uses from the OpenCV Model Zoo into .\models.
#   YuNet face detector  — MIT License
#   SFace face recognizer — Apache License 2.0
# Run from the repository root: pwsh scripts/download-models.ps1
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot '..\models'
New-Item -ItemType Directory -Force -Path $dir | Out-Null

$base = 'https://media.githubusercontent.com/media/opencv/opencv_zoo/main/models'
$files = @(
    'face_detection_yunet/face_detection_yunet_2023mar.onnx',
    'face_recognition_sface/face_recognition_sface_2021dec.onnx'
)

foreach ($f in $files) {
    $out = Join-Path $dir (Split-Path $f -Leaf)
    if (-not (Test-Path $out)) {
        Write-Host "Downloading $f"
        Invoke-WebRequest -Uri "$base/$f" -OutFile $out -UseBasicParsing
    }
    $size = (Get-Item $out).Length
    # A Git LFS pointer is ~130 bytes; the real models are hundreds of KB or more.
    if ($size -lt 100000) { Remove-Item $out; throw "$f looks like a Git LFS pointer ($size bytes), not the model." }
    $hash = (Get-FileHash $out -Algorithm SHA256).Hash
    Write-Host ("{0}  {1} bytes  SHA256 {2}" -f (Split-Path $f -Leaf), $size, $hash)
}
