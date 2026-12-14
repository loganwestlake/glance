# End-to-end check on a CI Windows runner: install Glance silently, confirm the service runs, then run the
# tray app's self-test (status → save face data → reset) as a STANDARD user, the way a real person runs it.
param([Parameter(Mandatory)] [string] $Installer)
$ErrorActionPreference = 'Stop'

& $Installer /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="$PWD\install.log" | Out-Null
$deadline = (Get-Date).AddSeconds(60)
do { Start-Sleep 2; $svc = Get-Service GlanceService -ErrorAction SilentlyContinue } until (($svc -and $svc.Status -eq 'Running') -or (Get-Date) -gt $deadline)
if (-not $svc -or $svc.Status -ne 'Running') {
    Get-Content install.log -Tail 40
    Get-ChildItem 'C:\ProgramData\Glance\logs' -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 40 }
    throw "GlanceService is not running (status: $($svc.Status))"
}
Write-Host "PASS: GlanceService is running."
$tray = 'C:\Program Files\Glance\GlanceTray.exe'

function Run-SelfTest([string] $label, [System.Management.Automation.PSCredential] $cred) {
    $out = "C:\Users\Public\glance-selftest-$label.txt"
    Remove-Item $out -ErrorAction SilentlyContinue
    $args = @('--selftest', $out)
    if ($cred) { $p = Start-Process $tray -ArgumentList $args -Credential $cred -LoadUserProfile -Wait -PassThru }
    else { $p = Start-Process $tray -ArgumentList $args -Wait -PassThru }
    $text = if (Test-Path $out) { Get-Content $out -Raw } else { "no result file (exit $($p.ExitCode))" }
    Write-Host "--- self-test as $label ---"; Write-Host $text
    return $text -match 'RESULT PASS'
}

# A normal, non-admin account, like the one a person uses day to day.
# (New-LocalUser, not "net user": net user stops to ask for confirmation on passwords over 14 characters.)
$pw = ConvertTo-SecureString ('Gl@nce-' + [guid]::NewGuid().ToString('N').Substring(0, 12)) -AsPlainText -Force
New-LocalUser -Name glancetest -Password $pw -AccountNeverExpires -PasswordNeverExpires | Out-Null
Add-LocalGroupMember -Group Users -Member glancetest
if ((Get-LocalGroupMember -Group Administrators).Name -match '\\glancetest$') { throw 'test user must not be an admin' }
$cred = New-Object System.Management.Automation.PSCredential("$env:COMPUTERNAME\glancetest", $pw)

$std = Run-SelfTest 'standard-user' $cred
$adm = Run-SelfTest 'admin' $null
if (-not $std) { Write-Host '::error::Self-test failed for a standard user.' }
if (-not $adm) { Write-Host '::error::Self-test failed for the admin user.' }
if (-not ($std -and $adm)) { exit 1 }
Write-Host 'PASS: setup service calls work for standard and admin users.'
