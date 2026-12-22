#requires -Version 5.1
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$msbuildexe = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\MSBuild.exe'
$project = Join-Path $root 'src\windowsphone-native\LumiaSecondScreen.csproj'
$builtXap = Join-Path $root 'src\windowsphone-native\bin\Release81\LumiaSecondScreen.xap'
$outputXap = Join-Path $root 'dist\LumiaSecondScreen.xap'

if (-not (Test-Path -LiteralPath $msbuildexe)) {
    throw "MSBuild not found: $msbuildexe"
}
if (-not (Test-Path -LiteralPath $project)) {
    throw "Project not found: $project"
}

& $msbuildexe $project /t:Rebuild /p:Configuration=Release /p:Platform=AnyCPU /v:minimal /nologo
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $builtXap)) {
    throw "MSBuild failed with exit code $LASTEXITCODE"
}

$makepri = Get-ChildItem -Path 'C:\Program Files (x86)\Windows Kits\8.1\bin' -Recurse -Filter 'MakePri.exe' -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x86\\' } |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $makepri) {
    $makepri = Get-ChildItem -Path 'C:\Program Files (x86)\Windows Kits\8.1\bin' -Recurse -Filter 'MakePri.exe' -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $makepri) {
    throw 'MakePri.exe from the Windows 8.1 SDK was not found.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$layout = Join-Path ([IO.Path]::GetTempPath()) ('LumiaSecondScreen-native-' + [Guid]::NewGuid().ToString('N'))
[System.IO.Compression.ZipFile]::ExtractToDirectory($builtXap, $layout)
try {
    $priConfig = Join-Path $layout 'priconfig.xml'
    & $makepri createconfig /cf $priConfig /dq zh-CN /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "MakePri createconfig failed ($LASTEXITCODE)" }
    & $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $layout 'resources.pri'))) {
        throw "MakePri resource generation failed ($LASTEXITCODE)"
    }
    Remove-Item -LiteralPath $priConfig -Force -ErrorAction SilentlyContinue

    $outDir = Split-Path $outputXap -Parent
    if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
    if (Test-Path -LiteralPath $outputXap) {
        $resolved = [IO.Path]::GetFullPath($outputXap)
        $expectedRoot = [IO.Path]::GetFullPath($root) + '\'
        if (-not $resolved.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to overwrite outside the repository: $resolved"
        }
        Remove-Item -LiteralPath $outputXap -Force
    }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($layout, $outputXap, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Write-Host "Built: $outputXap"
}
finally {
    Remove-Item -LiteralPath $layout -Recurse -Force -ErrorAction SilentlyContinue
}
