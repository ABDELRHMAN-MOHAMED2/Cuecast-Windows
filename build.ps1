[CmdletBinding()]
param([switch]$SkipMediaCheck)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\Cuecast\Cuecast.csproj'
$output = Join-Path $PSScriptRoot 'artifacts\App'

function Find-MediaTool([string]$Name) {
    $local = Join-Path $output "$Name.exe"
    if (Test-Path -LiteralPath $local -PathType Leaf) { return $local }
    $command = Get-Command "$Name.exe" -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($command) { return $command.Source }
    throw "Install $Name.exe on PATH or put it in $output. See README.md."
}

if (-not $SkipMediaCheck) {
    $ffmpeg = Find-MediaTool 'ffmpeg'
    $ffprobe = Find-MediaTool 'ffprobe'
    $filters = & $ffmpeg -hide_banner -filters
    if ($LASTEXITCODE -ne 0 -or -not ($filters -match '\bgfxcapture\b')) {
        throw 'FFmpeg must include the gfxcapture filter.'
    }
    $encoders = & $ffmpeg -hide_banner -encoders
    if ($LASTEXITCODE -ne 0 -or -not ($encoders -match '\blibx264\b') -or -not ($encoders -match '\blibx265\b')) {
        throw 'Use a full FFmpeg build with libx264 and libx265.'
    }
    & $ffprobe -version | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'FFprobe could not start.' }
}

dotnet restore $project --locked-mode --source https://api.nuget.org/v3/index.json
if ($LASTEXITCODE -ne 0) { throw 'NuGet restore failed.' }
dotnet publish $project --no-restore -c Release -o $output
if ($LASTEXITCODE -ne 0) { throw 'Publish failed. Close any running copy from this folder and try again.' }

foreach ($item in 'Cuecast.exe', 'ui\index.html', 'ui\bridge.js', 'LICENSE', 'CREDITS.txt', 'licenses\NAudio-LICENSE.txt', 'WebView2Loader.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $output $item))) { throw "Missing file $item" }
}
Write-Host "Built $output\Cuecast.exe"
