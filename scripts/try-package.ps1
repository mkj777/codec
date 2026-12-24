# Takes the package through its whole life: an installed published version updates to it, it runs, updates itself,
# is installed from scratch and removed again.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Out = "$env:TEMP\codec-package"
)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This installs Codec and removes it together with its data. Run it only on a machine that is thrown away afterwards.' }

$releases = (Resolve-Path "$PSScriptRoot\..\target\releases").Path
$published = 'https://github.com/mkj777/codec/releases/latest/download'
$folder = "$env:LOCALAPPDATA\Codec"
$current = "$folder\current"
$data = "$env:LOCALAPPDATA\Codec Game Library"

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

function Get-InstalledVersion {
    if (Test-Path "$current\sq.version") { ([xml](Get-Content -Raw "$current\sq.version")).package.metadata.version }
}

function Stop-Codec {
    Get-Process codec, codec-core -ErrorAction SilentlyContinue | Where-Object Path -Like "$folder\*" | Stop-Process -Force
    Start-Sleep -Seconds 1
}

function Invoke-Program([string]$program, [string[]]$arguments) {
    $process = Start-Process $program -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(180000)) { throw "$program did not end" }
    if ($process.ExitCode) { throw "$program ended with code $($process.ExitCode)" }
}

# Hands the core program one command and returns the first report that matches.
function Invoke-Core([string]$command, [string]$until, [int]$seconds = 180) {
    $start = [Diagnostics.ProcessStartInfo]::new("$current\codec-core.exe")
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

function Uninstall-Codec {
    Stop-Codec
    Invoke-Program "$folder\Update.exe" '--uninstall', '--silent'
    # The uninstaller deletes itself some seconds after its end.
    $gone = Wait-Until { -not (Test-Path "$folder\*") } 30
    Assert-That "nothing of the program is left $((Get-ChildItem $folder -ErrorAction SilentlyContinue).Name)" $gone
}

Write-Host '== The published version updates to this one'
Invoke-WebRequest "$published/Codec-win-Setup.exe" -OutFile "$env:TEMP\published.exe"
Invoke-Program "$env:TEMP\published.exe" '--silent'
$before = Get-InstalledVersion
Assert-That "the published version $before is installed" ([bool]$before)
Stop-Codec
Invoke-Program "$folder\Update.exe" 'apply', '--silent', '--norestart', '--package', "$releases\Codec-$Version-full.nupkg"
Assert-That "$before became $Version" (Wait-Until { (Get-InstalledVersion) -eq $Version })
Assert-That 'codec.exe carries the version' ((Get-Item "$current\codec.exe").VersionInfo.ProductVersion -eq $Version)
foreach ($part in 'codec-core.exe', 'ui\app.js', 'Assets\Riot', 'Assets\Epic') { Assert-That "$part is there" (Test-Path "$current\$part") }

Write-Host '== It runs'
New-Item -ItemType Directory -Force "$env:TEMP\first-start" | Out-Null
& "$PSScriptRoot\drive.ps1" -Exe "$current\codec.exe" -Data "$env:TEMP\first-start" -Out $Out -Do 'wait 5000; shot welcome; click 135 483; wait 8000; shot shelf'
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
Uninstall-Codec

Write-Host '== It installs and leaves nothing behind'
Invoke-Program "$releases\Codec-win-Setup.exe" '--silent'
Assert-That "$Version is installed" ((Get-InstalledVersion) -eq $Version)
Stop-Codec
$app = Start-Process "$current\codec.exe" -PassThru
Assert-That 'it stays open' (-not $app.WaitForExit(20000))
Assert-That 'it made its data folder' (Test-Path $data)
Uninstall-Codec
Assert-That 'its data is gone' (-not (Test-Path "$data\*"))
