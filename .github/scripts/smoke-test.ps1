# Launches the published app, visits every page with Ctrl+1..9 and saves a screenshot of each.
# Fails if the app exits or logs an unhandled exception.
param(
    [string]$Exe = "publish/SpaceGuard/SpaceGuard.exe",
    [string]$Out = "screenshots"
)
$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force $Out | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
}
"@

$logDir = Join-Path $env:LOCALAPPDATA "SpaceGuard\logs"
function Show-Log {
    if (Test-Path $logDir) { Get-ChildItem $logDir -Filter *.log | ForEach-Object { Get-Content $_.FullName } }
}

$proc = Start-Process -FilePath $Exe -PassThru
for ($i = 0; $i -lt 90 -and $proc.MainWindowHandle -eq 0 -and -not $proc.HasExited; $i++) {
    Start-Sleep -Milliseconds 500
    $proc.Refresh()
}
if ($proc.HasExited) { Show-Log; throw "SpaceGuard exited during startup (code $($proc.ExitCode))." }
if ($proc.MainWindowHandle -eq 0) { Show-Log; throw "SpaceGuard never showed its window." }
$hwnd = $proc.MainWindowHandle
[Win]::MoveWindow($hwnd, 0, 0, 1300, 840, $true) | Out-Null

function Save-Shot([string]$name) {
    Start-Sleep -Seconds 3
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($hwnd, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [Win]::PrintWindow($hwnd, $hdc, 2) | Out-Null   # PW_RENDERFULLCONTENT: works for WPF
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "Saved $name.png ($w x $h)"
}

function Send([string]$keys) {
    [Win]::SetForegroundWindow($hwnd) | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($keys)
}

function Assert-Alive([string]$where) {
    $proc.Refresh()
    if ($proc.HasExited) { Show-Log; throw "SpaceGuard crashed $where (code $($proc.ExitCode))." }
}

Start-Sleep -Seconds 4   # let the first-run tour finish animating in
Save-Shot "00-welcome-tour"
Send "{ENTER}"          # "Show me around"
Save-Shot "00b-welcome-tour-step2"
Send "{ESC}"            # close the tour
Assert-Alive "closing the welcome tour"

$pages = "dashboard", "smart-clean", "duplicates", "large-files", "space-map", "installed-apps", "optimize", "safety-center", "settings"
for ($i = 0; $i -lt $pages.Count; $i++) {
    Send "^$($i + 1)"
    Save-Shot ("{0:D2}-{1}" -f ($i + 1), $pages[$i])
    Assert-Alive "on the $($pages[$i]) page"
}

$errors = @(Show-Log | Select-String -Pattern "\[ERROR\]")
foreach ($e in $errors) { Write-Host "::warning::$($e.Line)" }
$fatal = @(Show-Log | Select-String -Pattern "Unhandled")
Stop-Process -Id $proc.Id -Force
if ($fatal.Count -gt 0) { Show-Log; throw "Unhandled exception(s) logged during the smoke test." }
Write-Host "Smoke test passed: $($pages.Count) pages visited, $($errors.Count) logged error(s)."

# Also put the screenshots in the log (collapsed), for tools that can read logs but not artifact storage.
Write-Host "::group::Screenshots (base64)"
foreach ($f in Get-ChildItem $Out -Filter *.png | Sort-Object Name) {
    $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName))
    for ($i = 0; $i -lt $b64.Length; $i += 8000) {
        Write-Host ("SGSHOT {0} {1}" -f $f.Name, $b64.Substring($i, [Math]::Min(8000, $b64.Length - $i)))
    }
}
Write-Host "::endgroup::"
