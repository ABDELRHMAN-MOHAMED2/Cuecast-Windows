[CmdletBinding()]
param([string]$Compiler = 'ISCC.exe')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\Cuecast\Cuecast.csproj'
$payload = Join-Path $root 'artifacts\installer\payload'
$release = Join-Path $root 'artifacts\release'
$downloads = Join-Path $root 'artifacts\downloads'
$bootstrap = Join-Path $downloads 'Webview2.exe'
New-Item -ItemType Directory -Force -Path $downloads, $release | Out-Null
if (Test-Path -LiteralPath $payload) { throw "Use a fresh checkout or move the previous payload out of $payload to avoid packaging stale files." }

if (-not (Test-Path -LiteralPath $bootstrap)) {
    Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrap
}
$signature = Get-AuthenticodeSignature -LiteralPath $bootstrap
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation,') {
    throw 'Invalid Microsoft WebView2 bootstrapper signature.'
}

dotnet publish $project -c Release -r win-x64 --self-contained true -o $payload --source https://api.nuget.org/v3/index.json -p:RestoreLockedMode=true -p:DebugType=None -p:DebugSymbols=false -p:Version=1.0.0
if ($LASTEXITCODE -ne 0) { throw 'Self-contained publish failed.' }
$runtime = Get-Content (Join-Path $payload 'Cuecast.runtimeconfig.json') -Raw | ConvertFrom-Json
$packages = (Get-Content (Join-Path $root 'src\Cuecast\obj\project.assets.json') -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys
foreach ($framework in $runtime.runtimeOptions.includedFrameworks) {
    $id = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $found = $false
    foreach ($folder in $packages) {
        $package = Join-Path $folder "$id\$($framework.version)"
        if (Test-Path -LiteralPath $package) {
            foreach ($file in Get-ChildItem -LiteralPath $package -File -Filter '*') {
                if ($file.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)') {
                    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $payload "licenses\$id-$($file.BaseName).txt")
                    $found = $true
                }
            }
            break
        }
    }
    if (-not $found) { throw "Missing license for $id" }
}
foreach ($item in 'Cuecast.exe','coreclr.dll','System.Windows.Forms.dll','WebView2Loader.dll','ui\bridge.js','CREDITS.txt','LICENSE') {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $item))) { throw "Missing payload file $item" }
}
& $Compiler (Join-Path $PSScriptRoot 'Cuecast.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$hash = (Get-FileHash -LiteralPath (Join-Path $release 'Setup.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii -Value "$hash  Setup.exe"
Write-Host "Setup.exe SHA256 $hash"
