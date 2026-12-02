<#
.SYNOPSIS
    Builds the release: one self-contained CtsvEditor.exe for 64-bit Windows (no .NET install needed).
.DESCRIPTION
    Runs the tests, then publishes to artifacts\CtsvEditor-<version>-win-x64.exe, where <version> comes
    from <Version> in src\CtsvEditor.App\CtsvEditor.App.csproj. Attach that file to a GitHub Release.
.EXAMPLE
    .\publish.ps1
.EXAMPLE
    .\publish.ps1 -SkipTests
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$project = 'src\CtsvEditor.App\CtsvEditor.App.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project" }

if (-not $SkipTests) {
    dotnet test --nologo -c Release
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}

$out = Join-Path $PSScriptRoot 'artifacts\publish'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
dotnet publish src\CtsvEditor.App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
if ($LASTEXITCODE) { throw 'Publish failed.' }

$exe = Join-Path $PSScriptRoot "artifacts\CtsvEditor-$version-win-x64.exe"
Copy-Item (Join-Path $out 'CtsvEditor.exe') $exe -Force
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $exe -Leaf)" | Set-Content "$exe.sha256" -Encoding ascii

Write-Host ''
Write-Host "Built $exe ($([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB)"
Write-Host "SHA-256 $hash"
