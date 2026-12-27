# Starts Codec with a data folder, uses it like a player and saves pictures of the whole window.
param(
  [Parameter(Mandatory)][string]$Data,
  [string]$Do = 'wait 3500; shot start',
  [string]$Out = "$env:TEMP\codec-shots",
  [string]$Exe = "$PSScriptRoot\..\target\fast\codec.exe",
  [switch]$Background
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Namespace Codec -Name Win -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
[DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
'@
[void][Codec.Win]::SetProcessDpiAwarenessContext([IntPtr](-4))
New-Item -ItemType Directory -Force $Out | Out-Null
$start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $Exe))
'--data-dir', (Resolve-Path $Data).Path | ForEach-Object { $start.ArgumentList.Add($_) }
$start.Environment['CODEC_SYNTHETIC_INPUT'] = '1'
if (-not $Background) { $start.Environment['CODEC_QUIET'] = '1' }
$start.UseShellExecute = $false
$app = [Diagnostics.Process]::Start($start)
$window = [IntPtr]::Zero
$latest = [DateTime]::Now.AddSeconds(30)
while ($true) {
  if ($app.HasExited) { throw "Codec ended with code $($app.ExitCode)" }
  if ([DateTime]::Now -gt $latest) { $app.Kill(); throw 'Codec opened no window' }
  $window = [Codec.Win]::FindWindowEx(0, $window, [NullString]::Value, 'Codec')
  $owner = 0
  [void][Codec.Win]::GetWindowThreadProcessId($window, [ref]$owner)
  if ($owner -eq $app.Id -and [Codec.Win]::IsWindowVisible($window)) { break }
  if ($window -eq 0) { Start-Sleep -Milliseconds 20 }
}
# Away from the main screen when there is another one, and behind the other windows. Size comes after the move, or the scale of the old screen counts.
$screen = ([Windows.Forms.Screen]::AllScreens | Where-Object { $_.Bounds.Width -gt $_.Bounds.Height } | Sort-Object Primary | Select-Object -First 1).Bounds
[void][Codec.Win]::SetWindowPos($window, 1, $screen.X + 60, $screen.Y + 60, 0, 0, 0x0011)
Start-Sleep -Milliseconds 60
[void][Codec.Win]::SetWindowPos($window, 0, 0, 0, 1296, 768, 0x0016)

function Send($message, $w, $x, $y) { [void][Codec.Win]::PostMessage($window, $message, $w, ($y -shl 16) -bor ($x -band 0xffff)) }
function Press($code) {
  $scan = [int64]([Codec.Win]::MapVirtualKey($code, 0) -shl 16)
  [void][Codec.Win]::PostMessage($window, 0x100, $code, 1 -bor $scan)
  Start-Sleep -Milliseconds 20
  [void][Codec.Win]::PostMessage($window, 0x101, $code, 0xC0000001 -bor $scan)
  Start-Sleep -Milliseconds 25
}
function Save($name) {
  $r = New-Object Codec.Win+Rect
  [void][Codec.Win]::GetWindowRect($window, [ref]$r)
  $picture = [Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
  $canvas = [Drawing.Graphics]::FromImage($picture)
  $dc = $canvas.GetHdc()
  [void][Codec.Win]::PrintWindow($window, $dc, 2)
  $canvas.ReleaseHdc($dc)
  $picture.Save("$Out\$name.png")
  "$Out\$name.png"
}

$held = 0
foreach ($step in $Do.Split(';')) {
  $what, [string[]]$rest = $step.Trim().Split(' ')
  switch ($what) {
    'wait' { Start-Sleep -Milliseconds $rest[0] }
    'move' { Send 0x200 $held $rest[0] $rest[1] }
    'down' { $held = 1; Send 0x201 1 $rest[0] $rest[1] }
    'up' { $held = 0; Send 0x202 0 $rest[0] $rest[1] }
    'click' { Send 0x200 0 $rest[0] $rest[1]; Start-Sleep -Milliseconds 40; Send 0x201 1 $rest[0] $rest[1]; Send 0x202 0 $rest[0] $rest[1] }
    'rclick' { Send 0x200 0 $rest[0] $rest[1]; Start-Sleep -Milliseconds 40; Send 0x204 2 $rest[0] $rest[1]; Send 0x205 0 $rest[0] $rest[1] }
    'back' { Send 0x20B 0x10020 $rest[0] $rest[1]; Send 0x20C 0x10000 $rest[0] $rest[1] }
    'wheel' { [void][Codec.Win]::PostMessage($window, 0x20A, [int64]$rest[0] -shl 16, 0) }
    'type' { $rest[0].ToUpper().ToCharArray() | ForEach-Object { Press ([int]$_) } }
    'key' { Press ([int]$rest[0]) }
    'size' { [void][Codec.Win]::SetWindowPos($window, 0, 0, 0, [int]$rest[0] + 16, [int]$rest[1] + 8, 0x0016) }
    'shot' { Save $rest[0] }
  }
}
if (-not $app.HasExited) {
  [void][Codec.Win]::PostMessage($window, 0x10, 0, 0)
  if (-not $app.WaitForExit(3000)) { $app.Kill() }
}
