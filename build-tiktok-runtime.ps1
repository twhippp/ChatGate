# Builds the private Python runtime that ships for TikTok:
#   <OutDir>\python.exe         embeddable Python for Windows x64
#   <OutDir>\tiktok_chat.py     the ChatGate sidecar
#   <OutDir>\Lib\site-packages  TikTokLive and its dependencies
# PythonBridge prefers this runtime and falls back to a system Python when it is
# missing (a dev run straight from bin\Release). No system Python is needed for 1.0.
param(
    [string]$PythonVersion = "3.14.3",
    [string]$TikTokLiveVersion = "6.6.5",
    [string]$OutDir = "dist/app/Python"
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repoRoot = $PSScriptRoot
if (-not (Test-Path (Join-Path $repoRoot "python\tiktok_chat.py"))) {
    throw "python\tiktok_chat.py not found; run this script from the ChatGate repository."
}
if (-not [System.IO.Path]::IsPathRooted($OutDir)) {
    $OutDir = Join-Path $repoRoot $OutDir
}

$stamp = "python=$PythonVersion`ntiktoklive=$TikTokLiveVersion"
$marker = Join-Path $OutDir "tiktok-runtime.txt"
if ((Test-Path (Join-Path $OutDir "python.exe")) -and (Test-Path $marker) -and
    ((Get-Content -Raw $marker).Trim() -eq $stamp.Trim())) {
    Write-Host "TikTok runtime is already up to date: $OutDir"
    exit 0
}

$cache = Join-Path $env:TEMP "chatgate-tiktok-runtime"
New-Item -ItemType Directory -Force $cache | Out-Null

$zipName = "python-$PythonVersion-embed-amd64.zip"
$zipPath = Join-Path $cache $zipName
if (-not (Test-Path $zipPath)) {
    $url = "https://www.python.org/ftp/python/$PythonVersion/$zipName"
    Write-Host "Downloading $url"
    Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing
}
$getPip = Join-Path $cache "get-pip.py"
if (-not (Test-Path $getPip)) {
    Write-Host "Downloading get-pip.py"
    Invoke-WebRequest -Uri "https://bootstrap.pypa.io/get-pip.py" -OutFile $getPip -UseBasicParsing
}

if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force $OutDir | Out-Null

Write-Host "Extracting Python $PythonVersion to $OutDir"
Expand-Archive -Path $zipPath -DestinationPath $OutDir -Force

# Embeddable Python ignores site-packages until "import site" is enabled in the ._pth file.
$pth = Get-ChildItem -Path $OutDir -Filter "python*._pth" | Select-Object -First 1
if (-not $pth) { throw "No ._pth file in the Python embeddable package." }
$lines = @(Get-Content $pth.FullName | ForEach-Object {
    if ($_ -match '^\s*#\s*import site\s*$') { "import site" } else { $_ }
})
if (-not ($lines -contains "import site")) { $lines += "import site" }
Set-Content -Path $pth.FullName -Value $lines -Encoding ASCII

$python = Join-Path $OutDir "python.exe"
Write-Host "Installing pip into the private runtime"
& $python $getPip --no-warn-script-location --disable-pip-version-check
if ($LASTEXITCODE -ne 0) { throw "get-pip.py failed with exit code $LASTEXITCODE" }

# protobuf3-to-dict ships only as a source archive and builds with the legacy
# setuptools backend, so give pip setuptools and skip the empty build isolation.
& $python -m pip install --no-warn-script-location --disable-pip-version-check `
    --no-cache-dir setuptools wheel
if ($LASTEXITCODE -ne 0) { throw "pip install setuptools failed with exit code $LASTEXITCODE" }

$site = Join-Path $OutDir "Lib\site-packages"
New-Item -ItemType Directory -Force $site | Out-Null
Write-Host "Installing TikTokLive==$TikTokLiveVersion"
# Pinned to the versions TikTokLive 6.6.5 was verified with. pyee 16 removed
# pyee.base.Handler, which TikTokLive imports, so an unpinned install breaks it.
$packages = @(
    "TikTokLive==$TikTokLiveVersion",
    "async-timeout==5.0.1",
    "anyio==4.13.0",
    "betterproto==2.0.0b7",
    "certifi==2026.2.25",
    "ffmpy==1.0.0",
    "grpclib==0.4.9",
    "h2==3.2.0",
    "h11==0.16.0",
    "hpack==3.0.0",
    "httpcore==1.0.9",
    "httpx==0.28.1",
    "hyperframe==5.2.0",
    "idna==3.19",
    "mashumaro==3.20",
    "multidict==6.7.1",
    "protobuf==5.29.6",
    "protobuf3-to-dict==0.1.5",
    "pyee==13.0.1",
    "python-dateutil==2.9.0.post0",
    "python-socks==2.8.1",
    "six==1.17.0",
    "typing-extensions==4.15.0",
    "websockets==13.1",
    "websockets-proxy==0.1.3"
)
& $python -m pip install --no-warn-script-location --disable-pip-version-check --no-cache-dir `
    --no-build-isolation --target $site @packages
if ($LASTEXITCODE -ne 0) { throw "pip install TikTokLive failed with exit code $LASTEXITCODE" }

# pip, setuptools and wheel are build tools, not part of the sidecar.
foreach ($name in @("pip*", "setuptools*", "wheel*", "pkg_resources*", "_distutils_hack*", "distutils-precedence.pth")) {
    Get-ChildItem -Path $site -Filter $name -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
}

Copy-Item (Join-Path $repoRoot "python\tiktok_chat.py") (Join-Path $OutDir "tiktok_chat.py") -Force

# Prove the private runtime imports the library with no help from a system Python.
$env:PYTHONPATH = ""
& $python -c "import TikTokLive; print('TikTokLive', TikTokLive.__version__)"
if ($LASTEXITCODE -ne 0) { throw "The bundled runtime could not import TikTokLive." }

Set-Content -Path $marker -Value $stamp -Encoding ASCII
$size = (Get-ChildItem -Path $OutDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
Write-Host ("TikTok runtime ready: {0} ({1:N1} MB)" -f $OutDir, ($size / 1MB))
