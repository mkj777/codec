# Takes the package through its whole life: an installed published version updates to it, it runs, updates itself,
# is installed from scratch, waits in the tray and is removed again.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Out = "$env:TEMP\sundown-package"
)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This installs Sundown and removes it together with its data. Run it only on a machine that is thrown away afterwards.' }

$releases = (Resolve-Path "$PSScriptRoot\..\target\releases").Path
$published = 'https://github.com/mkj777/sundown/releases/latest/download'
$folder = "$env:LOCALAPPDATA\Codec"
$current = "$folder\current"
$startup = 'HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run'
$programs = [Environment]::GetFolderPath('Programs')

function Assert-That([string]$what, [bool]$holds) {
    if (-not $holds) { throw "Not true: $what" }
    Write-Host "ok  $what"
}

function Wait-Until([scriptblock]$condition, [int]$seconds = 90) {
    $end = [DateTime]::Now.AddSeconds($seconds)
    while (-not (& $condition)) {
        if ([DateTime]::Now -gt $end) { return $false }
        Start-Sleep -Milliseconds 500
    }
    $true
}

# Versions before 0.10.0 made the first one, and it stays in use.
function Get-DataFolder {
    $former = "$env:LOCALAPPDATA\Codec Game Library"
    (Test-Path $former) ? $former : "$env:LOCALAPPDATA\Sundown Library"
}

function Assert-Named {
    Assert-That 'the Start menu says Sundown' (Wait-Until { (Test-Path "$programs\Sundown.lnk") -and -not (Test-Path "$programs\Codec.lnk") } 20)
    $entry = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Codec'
    Assert-That "the installed apps say $($entry.DisplayName) by $($entry.Publisher)" ($entry.DisplayName -eq 'Sundown' -and $entry.Publisher -notmatch 'Codec')
}

function Get-InstalledVersion {
    if (Test-Path "$current\sq.version") { ([xml](Get-Content -Raw "$current\sq.version")).package.metadata.version }
}

function Stop-Sundown {
    Get-Process sundown, sundown-core, codec -ErrorAction SilentlyContinue | Where-Object Path -Like "$folder\*" | Stop-Process -Force
    Start-Sleep -Seconds 1
}

function Invoke-Program([string]$program, [string[]]$arguments) {
    $process = Start-Process $program -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(180000)) { throw "$program did not end" }
    if ($process.ExitCode) { throw "$program ended with code $($process.ExitCode)" }
}

# Hands the core program one command and returns the first report that matches.
function Invoke-Core([string]$command, [string]$until, [int]$seconds = 180) {
    $start = [Diagnostics.ProcessStartInfo]::new("$current\sundown-core.exe")
    $start.Arguments = "--data-dir `"$env:TEMP\core-data`""
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.UseShellExecute = $false
    $core = [Diagnostics.Process]::Start($start)
    $core.StandardInput.WriteLine($command)
    $end = [DateTime]::Now.AddSeconds($seconds)
    try {
        while ($true) {
            $line = $core.StandardOutput.ReadLineAsync()
            if (-not $line.Wait([Math]::Max(1, ($end - [DateTime]::Now).TotalMilliseconds))) { throw "No answer to $command" }
            if ($null -eq $line.Result) { throw "The core program ended without an answer to $command" }
            if ($line.Result -match $until) { return $line.Result }
        }
    }
    finally {
        $core.StandardInput.Close()
        if (-not $core.WaitForExit(20000)) { $core.Kill() }
    }
}

# Velopack always leaves its log and a mark of its own.
function Get-Leftovers {
    (Get-ChildItem $folder -Force -ErrorAction SilentlyContinue).Name | Where-Object { $_ -notin '.dead', 'velopack.log' }
}

function Uninstall-Sundown {
    Stop-Sundown
    Invoke-Program "$folder\Update.exe" '--uninstall', '--silent'
    # The uninstaller deletes itself some seconds after its end.
    $gone = Wait-Until { -not (Get-Leftovers) } 30
    Assert-That "nothing of the program is left $(Get-Leftovers)" $gone
}

Write-Host '== The published version updates to this one'
try { Invoke-WebRequest "$published/Sundown-win-Setup.exe" -OutFile "$env:TEMP\published.exe" }
catch { Invoke-WebRequest "$published/Codec-win-Setup.exe" -OutFile "$env:TEMP\published.exe" }
Invoke-Program "$env:TEMP\published.exe" '--silent'
$before = Get-InstalledVersion
Assert-That "the published version $before is installed" ([bool]$before)
Stop-Sundown
Invoke-Program "$folder\Update.exe" 'apply', '--silent', '--norestart', '--package', "$releases\Codec-$Version-full.nupkg"
Assert-That "$before became $Version" (Wait-Until { (Get-InstalledVersion) -eq $Version })
Assert-Named
Assert-That 'sundown.exe carries the version' ((Get-Item "$current\sundown.exe").VersionInfo.ProductVersion -eq $Version)
foreach ($part in 'sundown-core.exe', 'ui\app.js') { Assert-That "$part is there" (Test-Path "$current\$part") }

Write-Host '== It runs'
New-Item -ItemType Directory -Force "$env:TEMP\first-start" | Out-Null
& "$PSScriptRoot\drive.ps1" -Exe "$current\sundown.exe" -Data "$env:TEMP\first-start" -Out $Out -Do 'wait 5000; shot welcome; click 135 483; wait 30000; shot shelf'
Copy-Item "$env:TEMP\first-start\Logs\*" $Out
Assert-That 'it leaves no crash behind' (-not (Test-Path "$env:TEMP\first-start\crash.log"))

Write-Host '== It updates itself'
$answer = Invoke-Core '{"do":"update","asked":true}' '"status":"(Ready|NoUpdateFound|Error|DevelopmentMode)"'
Write-Host $answer
Assert-That 'it knows that it is installed' ($answer -notmatch 'DevelopmentMode')
if ($answer -match 'Ready') {
    [void](Invoke-Core '{"do":"restart"}' '"on":"quit"')
    Assert-That "$Version became a published version" (Wait-Until { (Get-InstalledVersion) -ne $Version })
}
elseif ($answer -match 'Error') { Write-Host '::warning::The published versions could not be asked for, so the update was not tried.' }
Uninstall-Sundown

Write-Host '== It installs and leaves nothing behind'
Invoke-Program "$releases\Sundown-win-Setup.exe" '--silent'
Assert-That "$Version is installed" ((Get-InstalledVersion) -eq $Version)
Assert-Named
Stop-Sundown
$app = Start-Process "$current\sundown.exe" -PassThru
Assert-That 'it stays open' (-not $app.WaitForExit(20000))
Assert-That 'it made its data folder' (Test-Path (Get-DataFolder))
Stop-Sundown

Write-Host '== It starts with Windows and waits in the tray'
[Microsoft.Win32.Registry]::SetValue($startup, 'Sundown', "`"$current\sundown.exe`" --background")
$hidden = Start-Process "$current\sundown.exe" '--background' -PassThru
Assert-That 'it waits' (-not $hidden.WaitForExit(5000))
$hidden.Refresh()
Assert-That 'no window shows' ($hidden.MainWindowHandle -eq 0)
$second = Start-Process "$current\sundown.exe" -PassThru
Assert-That 'a second start ends at once' ($second.WaitForExit(10000))
Assert-That 'the first one opens its window' (Wait-Until { $hidden.Refresh(); $hidden.MainWindowHandle -ne 0 } 20)
Uninstall-Sundown
Assert-That 'its data is gone' (-not (Test-Path "$(Get-DataFolder)\*"))
Assert-That 'Windows no longer starts it' ($null -eq [Microsoft.Win32.Registry]::GetValue($startup, 'Sundown', $null))
