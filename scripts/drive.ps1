# Starts Sundown with a data folder, uses it like a player and saves pictures of the whole window.
# Sundown runs on a desktop of its own that no screen shows: it takes neither the pointer nor the focus from whoever works at this PC.
param(
  [Parameter(Mandatory)][string]$Data,
  [string]$Do = 'wait 3500; shot start',
  [string]$Out = "$env:TEMP\sundown-shots",
  [string]$Exe = "$PSScriptRoot\..\target\fast\sundown.exe",
  [switch]$Background
)
$ErrorActionPreference = 'Stop'
# The usual thread of PowerShell owns a window, which ties it to the desktop of the player.
if ([Threading.Thread]::CurrentThread.GetApartmentState() -eq 'STA') {
  pwsh -NoProfile -MTA -File $PSCommandPath @PSBoundParameters
  if ($LASTEXITCODE) { throw 'The session with Sundown failed' }
  return
}
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Namespace Sundown -Name Win -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
[StructLayout(LayoutKind.Sequential)] public struct Spot { public int X, Y; }
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Startup {
  public int Size; public string A, Desktop, B; public int C, D, E, F, G, H, I, J; public short K, L; public IntPtr M, N, O, P;
}
[StructLayout(LayoutKind.Sequential)] public struct Started { public IntPtr Process, Thread; public int Id, ThreadId; }
[StructLayout(LayoutKind.Sequential)] public struct Limits {
  public long A, B; public uint Flags; public UIntPtr C, D; public uint E; public UIntPtr F; public uint G, H; public ulong I, J, K, L, M, N; public UIntPtr O, P, Q, R;
}
[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
[DllImport("user32.dll", SetLastError = true)] public static extern bool SetThreadDesktop(IntPtr desktop);
[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CreateProcessW(string app, System.Text.StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref Startup startup, out Started started);
[DllImport("kernel32.dll")] public static extern IntPtr CreateJobObjectW(IntPtr security, IntPtr name);
[DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
[DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref Spot p);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
[DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
[DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
'@
[void][Sundown.Win]::SetThreadDpiAwarenessContext([IntPtr](-4))
New-Item -ItemType Directory -Force $Out | Out-Null

function Assert-Call([string]$what, [bool]$worked) {
  if (-not $worked) { throw "$what failed: $([ComponentModel.Win32Exception]::new([Runtime.InteropServices.Marshal]::GetLastWin32Error()).Message)" }
}
$name = "sundown-test-$([guid]::NewGuid().ToString('N'))"
$desktop = [Sundown.Win]::CreateDesktopW($name, 0, 0, 0, 0x10000000, 0)
Assert-Call 'Making a desktop' ($desktop -ne 0)
Assert-Call 'Moving to that desktop' ([Sundown.Win]::SetThreadDesktop($desktop))

$startup = [Sundown.Win+Startup]@{ Desktop = $name }
$startup.Size = [Runtime.InteropServices.Marshal]::SizeOf($startup)
$started = [Sundown.Win+Started]::new()
$env:CODEC_SYNTHETIC_INPUT = '1'
$env:CODEC_QUIET = $Background ? $null : '1'
$line = [Text.StringBuilder]::new("`"$((Resolve-Path $Exe).Path)`" --data-dir `"$((Resolve-Path $Data).Path.TrimEnd('\'))`"")
Assert-Call 'Starting Sundown' ([Sundown.Win]::CreateProcessW([NullString]::Value, $line, 0, 0, $false, 0, 0, [NullString]::Value, [ref]$startup, [ref]$started))
$env:CODEC_SYNTHETIC_INPUT = $env:CODEC_QUIET = $null
$app = [Diagnostics.Process]::GetProcessById($started.Id)

# Sundown ends with this script, however the script ends. Nobody would see it stay.
$limits = [Sundown.Win+Limits]@{ Flags = 0x2000 }
$job = [Sundown.Win]::CreateJobObjectW(0, 0)
Assert-Call 'Tying Sundown to this script' ([Sundown.Win]::SetInformationJobObject($job, 9, [ref]$limits, [Runtime.InteropServices.Marshal]::SizeOf($limits)) -and
  [Sundown.Win]::AssignProcessToJobObject($job, $started.Process))

$window = [IntPtr]::Zero
$latest = [DateTime]::Now.AddSeconds(30)
while ($true) {
  if ($app.HasExited) { throw "Sundown ended with code $($app.ExitCode)" }
  if ([DateTime]::Now -gt $latest) { throw 'Sundown opened no window' }
  $window = [Sundown.Win]::FindWindowEx(0, $window, [NullString]::Value, 'Sundown')
  $owner = 0
  [void][Sundown.Win]::GetWindowThreadProcessId($window, [ref]$owner)
  if ($owner -eq $app.Id -and [Sundown.Win]::IsWindowVisible($window)) { break }
  if ($window -eq 0) { Start-Sleep -Milliseconds 20 }
}
# Size comes after the move, or the scale of the old screen counts.
$screen = ([Windows.Forms.Screen]::AllScreens | Where-Object { $_.Bounds.Width -gt $_.Bounds.Height } | Sort-Object Primary | Select-Object -First 1).Bounds
[void][Sundown.Win]::SetWindowPos($window, 0, $screen.X + 60, $screen.Y + 60, 0, 0, 0x0015)
Start-Sleep -Milliseconds 60
[void][Sundown.Win]::SetWindowPos($window, 0, 0, 0, 1296, 768, 0x0016)

function Get-Place($x, $y) { ([int64]$y -shl 16) -bor ([int64]$x -band 0xffff) }
function Send($message, $w, $x, $y) { [void][Sundown.Win]::PostMessage($window, $message, $w, (Get-Place $x $y)) }
$held = 0
$over = 0
# As Windows does it: ask the window what lies under the pointer, then say where it moved.
# Leaving the maximize button is told after the next move, the harder order of the two that occur.
function Move-Pointer($x, $y) {
  $spot = [Sundown.Win+Spot]@{ X = $x; Y = $y }
  [void][Sundown.Win]::ClientToScreen($window, [ref]$spot)
  $at = Get-Place $spot.X $spot.Y
  $before = $over
  $script:over = $held ? 1 : [int][Sundown.Win]::SendMessageW($window, 0x84, 0, $at)
  if ($over -eq 1) { Send 0x200 $held $x $y }
  else {
    if ($before -eq 1) { [void][Sundown.Win]::PostMessage($window, 0x2A3, 1, 0) }
    [void][Sundown.Win]::PostMessage($window, 0xA0, $over, $at)
  }
  if ($before -gt 1 -and $over -eq 1) { [void][Sundown.Win]::PostMessage($window, 0x2A2, 1, 0) }
}
function Press($code) {
  $scan = [int64]([Sundown.Win]::MapVirtualKey($code, 0) -shl 16)
  [void][Sundown.Win]::PostMessage($window, 0x100, $code, 1 -bor $scan)
  Start-Sleep -Milliseconds 20
  [void][Sundown.Win]::PostMessage($window, 0x101, $code, 0xC0000001 -bor $scan)
  Start-Sleep -Milliseconds 25
}
function Save($name) {
  $r = New-Object Sundown.Win+Rect
  [void][Sundown.Win]::GetWindowRect($window, [ref]$r)
  $picture = [Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
  $canvas = [Drawing.Graphics]::FromImage($picture)
  $dc = $canvas.GetHdc()
  [void][Sundown.Win]::PrintWindow($window, $dc, 2)
  $canvas.ReleaseHdc($dc)
  $picture.Save("$Out\$name.png")
  "$Out\$name.png"
}

# Asks the window again and again whether it answers. What it does in between keeps the player waiting.
function Measure-Answers($ms) {
  $waits = [Collections.Generic.List[double]]::new()
  $all = [Diagnostics.Stopwatch]::StartNew()
  while ($all.ElapsedMilliseconds -lt $ms) {
    $one = [Diagnostics.Stopwatch]::StartNew()
    [void][Sundown.Win]::SendMessageW($window, 0, 0, 0)
    $waits.Add($one.Elapsed.TotalMilliseconds)
    Start-Sleep -Milliseconds 5
  }
  $long = @($waits | Where-Object { $_ -gt 50 } | Sort-Object -Descending)
  "no answer: longest {0:N0} ms, {1} times over 50 ms, {2:N0} ms in all; {3}" -f ($waits | Measure-Object -Maximum).Maximum, $long.Count, ($long | Measure-Object -Sum).Sum, (($long | Select-Object -First 8 | ForEach-Object { '{0:N0}' -f $_ }) -join ' ')
}

# Holds the button and moves down and up again between two heights, as on a scroll bar, for so long. Like a good
# mouse it tells a new place a thousand times a second, if the window keeps up.
function Measure-Drag([int]$x, [int]$from, [int]$to, [int]$ms) {
  $waits = [Collections.Generic.List[double]]::new()
  Move-Pointer $x $from
  Send 0x201 1 $x $from
  $script:held = 1
  $all = [Diagnostics.Stopwatch]::StartNew()
  while ($all.ElapsedMilliseconds -lt $ms) {
    $turn = ($all.ElapsedMilliseconds % 2000) / 1000
    $y = [int]($from + ($to - $from) * ($turn -gt 1 ? 2 - $turn : $turn))
    $one = [Diagnostics.Stopwatch]::StartNew()
    [void][Sundown.Win]::SendMessageW($window, 0x200, 1, (Get-Place $x $y))
    $waits.Add($one.Elapsed.TotalMilliseconds)
    while ($one.Elapsed.TotalMilliseconds -lt 1) { [Threading.Thread]::SpinWait(50) }
  }
  Send 0x202 0 $x $y
  $script:held = 0
  $sorted = @($waits | Sort-Object)
  "drag: {0} moves, each held the window for {1:N1} ms (median), {2:N1} ms (p95), {3:N1} ms (longest)" -f $sorted.Count, $sorted[[int]($sorted.Count * 0.5)], $sorted[[int](($sorted.Count - 1) * 0.95)], $sorted[-1]
}

foreach ($step in $Do.Split(';')) {
  $what, [string[]]$rest = $step.Trim().Split(' ')
  switch ($what) {
    'wait' { Start-Sleep -Milliseconds $rest[0] }
    'move' { Move-Pointer $rest[0] $rest[1] }
    'leave' { [void][Sundown.Win]::PostMessage($window, ($over -eq 1 ? 0x2A3 : 0x2A2), 1, 0); $over = 0 }
    'down' { $held = 1; Send 0x201 1 $rest[0] $rest[1] }
    'up' { $held = 0; Send 0x202 0 $rest[0] $rest[1] }
    'click' { Move-Pointer $rest[0] $rest[1]; Start-Sleep -Milliseconds 40; Send 0x201 1 $rest[0] $rest[1]; Send 0x202 0 $rest[0] $rest[1] }
    'rclick' { Move-Pointer $rest[0] $rest[1]; Start-Sleep -Milliseconds 40; Send 0x204 2 $rest[0] $rest[1]; Send 0x205 0 $rest[0] $rest[1] }
    'back' { Send 0x20B 0x10020 $rest[0] $rest[1]; Send 0x20C 0x10000 $rest[0] $rest[1] }
    'wheel' { [void][Sundown.Win]::PostMessage($window, 0x20A, [int64]$rest[0] -shl 16, 0) }
    'type' { $rest[0].ToUpper().ToCharArray() | ForEach-Object { Press ([int]$_) } }
    'key' { Press ([int]$rest[0]) }
    'size' { [void][Sundown.Win]::SetWindowPos($window, 0, 0, 0, [int]$rest[0] + 16, [int]$rest[1] + 8, 0x0016) }
    'open' { [void][Sundown.Win]::PostMessage($window, 0x8052, 0, 0) }
    'shot' { Save $rest[0] }
    'pulse' { Measure-Answers $rest[0] }
    'drag' { Measure-Drag $rest[0] $rest[1] $rest[2] $rest[3] }
    default { throw "There is no step '$what'" }
  }
}
if (-not $app.HasExited) {
  [void][Sundown.Win]::PostMessage($window, 0x10, 0, 0)
  if (-not $app.WaitForExit(3000)) { $app.Kill() }
}
