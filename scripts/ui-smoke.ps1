# UI smoke test for the tray app, run by CI on a Windows runner (no camera, no Glance service).
# 1. Opens the setup window, screenshots it, clicks "Get Started" with a real mouse click and checks that the
#    window moved on (to "Camera Unavailable", since the runner has no camera).
# 2. Opens the panel and Settings for screenshots.
# Usage: pwsh scripts/ui-smoke.ps1 -App <folder with GlanceTray.exe and models\> -Out <screenshot folder>
param([Parameter(Mandatory)] [string] $App, [Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Out | Out-Null
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(150);
    mouse_event(2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
}
'@

function Shot([string] $name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}
Add-Type -AssemblyName System.Windows.Forms

function Find-Window([int] $procId, [string] $title, [int] $timeoutSec = 20) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $cond = New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)),
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $title)))
        $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 300
    }
    throw "Window '$title' did not appear"
}

function Has-Text($window, [string] $text) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    return [bool]$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-Text($window, [string] $text) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

$exe = Join-Path $App 'GlanceTray.exe'
$failed = $false

# --- Setup window: Get Started must move on ---
$p = Start-Process $exe -ArgumentList '--setup' -PassThru
try {
    $w = Find-Window $p.Id 'Set Up Glance'
    Start-Sleep -Seconds 2
    [W]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 500
    Shot '1-setup-intro'
    if (-not (Has-Text $w 'How to Set Up Glance')) { throw 'Intro text missing' }

    $label = Find-Text $w 'Get Started'
    if (-not $label) { throw "'Get Started' not found" }
    $r = $label.Current.BoundingRectangle
    [W]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))

    $deadline = (Get-Date).AddSeconds(25)
    $moved = $false
    while ((Get-Date) -lt $deadline) {
        if ((Has-Text $w 'Camera Unavailable') -or (Has-Text $w 'Position your face within the frame.')) { $moved = $true; break }
        Start-Sleep -Milliseconds 500
    }
    Shot '2-setup-after-get-started'
    if ($moved) { Write-Host 'PASS: Get Started moved to the next screen.' }
    else { Write-Host '::error::FAIL: clicking Get Started did nothing.'; $failed = $true }
}
finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 1 }

# --- Password box: focusing it and typing must not crash (keyboard-language lookup) ---
$p = Start-Process $exe -ArgumentList '--password' -PassThru
try {
    $w = Find-Window $p.Id 'Glance Password'
    Start-Sleep -Seconds 2
    [W]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'PasswordBox')
    $box = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if (-not $box) { throw 'PasswordBox not found' }
    $r = $box.Current.BoundingRectangle
    [W]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
    Start-Sleep -Milliseconds 500
    [System.Windows.Forms.SendKeys]::SendWait('abc123')
    Start-Sleep -Seconds 2
    Shot '5-password'
    # Glance shows unexpected errors in a message box (a #32770 dialog) owned by its process.
    $dlgCond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')))
    $dlg = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $dlgCond)
    if ($dlg -or $p.HasExited) {
        $msg = if ($dlg) { ($dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' | ' } else { 'process exited' }
        Write-Host "::error::FAIL: typing in the password box raised an error: $msg"
        $failed = $true
    }
    else { Write-Host 'PASS: password box accepts typing.' }
}
catch { Write-Host "::error::FAIL: password box check: $_"; $failed = $true }
finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 1 }

# --- Panel and Settings: screenshots only ---
foreach ($case in @(@{ Arg = '--panel'; Title = 'Glance'; Name = '3-panel' }, @{ Arg = '--settings'; Title = 'Glance Settings'; Name = '4-settings' })) {
    $p = Start-Process $exe -ArgumentList $case.Arg -PassThru
    try {
        $w = Find-Window $p.Id $case.Title
        Start-Sleep -Seconds 3
        Shot $case.Name
        Write-Host "Captured $($case.Name)"
    }
    catch { Write-Host "::warning::$($case.Name): $_"; Shot "$($case.Name)-error" }
    finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 1 }
}

if ($failed) { exit 1 }
