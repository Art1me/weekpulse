param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

if (Test-Path 'D:\Cache') {
    $env:DOTNET_CLI_HOME = 'D:\Cache\dotnet-cli'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:NUGET_PACKAGES = 'D:\Cache\nuget'
}

$dotnet = if (Test-Path 'D:\Soft\dotnet\dotnet.exe') { 'D:\Soft\dotnet\dotnet.exe' } else { 'dotnet' }
$sln = Join-Path $root 'WeekPulse.sln'
$csproj = Join-Path $root 'src\WeekPulse\WeekPulse.csproj'
$pubDir = Join-Path $root 'publish\win-x64'
$distDir = Join-Path $root 'dist'

if (-not $SkipTests) {
    Write-Host '=== Running WeekPulse unit tests ==='
    & $dotnet test $sln -c Release --filter "FullyQualifiedName!~LiveTpu"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (Test-Path $pubDir) { Remove-Item -Path $pubDir -Recurse -Force }
if (Test-Path $distDir) { Remove-Item -Path $distDir -Recurse -Force }
New-Item -ItemType Directory -Path $pubDir -Force | Out-Null
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

Write-Host '=== Publishing self-contained win-x64 single-file executable ==='
& $dotnet publish $csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $pubDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exePath = Join-Path $pubDir 'WeekPulse.exe'
if (-not (Test-Path $exePath)) {
    throw "Published executable not found at $exePath"
}

$setupPath = Join-Path $distDir 'WeekPulseSetup.exe'
Copy-Item -Path $exePath -Destination $setupPath -Force

$zipPath = Join-Path $distDir 'WeekPulse-Portable-win-x64.zip'
Compress-Archive -Path $exePath -DestinationPath $zipPath -Force

Write-Host ''
Write-Host '=== Release artifacts ready ==='
Get-Item $setupPath, $zipPath | Format-Table Name, Length, FullName -AutoSize
