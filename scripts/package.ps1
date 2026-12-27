# Builds Sundown as it is installed: the app in target\package, the installer and the update package in target\releases.
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+([+-][0-9A-Za-z.-]+)?$')]
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repo = Split-Path -Parent $PSScriptRoot
$package = Join-Path $repo 'target\package'
$releases = Join-Path $repo 'target\releases'
$env:Path += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
$env:CODEC_VERSION = $Version

Push-Location $repo
try {
    foreach ($folder in $package, $releases) {
        if (Test-Path $folder) { Remove-Item -Recurse -Force $folder }
    }
    New-Item -ItemType Directory $package | Out-Null

    pnpm --dir ui install --frozen-lockfile
    pnpm --dir ui exec vite build
    Copy-Item -Recurse ui\dist $package\ui

    dotnet publish core\core.csproj -c Release -o target\core -p:Version=$Version
    Copy-Item target\core\sundown-core.exe $package

    cargo build --locked --release -p codec
    Copy-Item target\release\sundown.exe $package

    dotnet tool restore
    dotnet vpk pack --packId Codec --packVersion $Version --packDir $package `
        --mainExe sundown.exe --packTitle Sundown --packAuthors 'Maximilian Kielholz' `
        --icon app\icon.ico --outputDir $releases
    # The package id stays Codec, so that the installer replaces an older version instead of joining it.
    foreach ($file in 'win-Setup.exe', 'win-Portable.zip') { Move-Item "$releases\Codec-$file" "$releases\Sundown-$file" }
}
finally {
    Pop-Location
}
