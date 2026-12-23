#requires -Version 5.1
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$projectDir = Join-Path $root 'src\windowsphone-winrt'
$project = Join-Path $projectDir 'LumiaH264Probe.csproj'
$layout = Join-Path $projectDir 'bin\ARM\Release'
$exe = Join-Path $layout 'LumiaH264Probe.exe'
$appx = Join-Path $root 'dist\LumiaSecondScreen-h264.appx'
$guid = 'd62f3c56-2b31-4e1a-9b0e-7b4eadd55f04'

$msbuild = $null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path -LiteralPath $vswhere) {
    $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' 2>$null
    $msbuild = $found | Select-Object -First 1
}
if (-not $msbuild -or -not (Test-Path -LiteralPath $msbuild)) {
    $msbuild = 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe'
}
if (-not (Test-Path -LiteralPath $msbuild)) { throw "MSBuild not found. Set the VS18 MSBuild path in build-winrt.ps1." }

# This is a code-only WinRT page (no XAML), so the old WP8.1 XAML compiler is
# not involved. VS18's UWP AppxPackage validation intentionally rejects the
# WP8.1 manifest (APPX0501) after the exe has been produced; packaging below
# uses the Windows 8.1 MakeAppx instead.
& $msbuild $project /t:Build /p:Configuration=Release /p:Platform=ARM /v:minimal /nologo
if (-not (Test-Path -LiteralPath $exe)) { throw 'WinRT build did not produce LumiaH264Probe.exe' }

# A clean VS18 build stops at MakePri before it emits AppxManifest.xml. Generate
# the MakeAppx input from the source manifest (the placeholders MSBuild would
# normally expand are small: the exe token and the ARM identity architecture).
$manifest = [IO.File]::ReadAllText((Join-Path $projectDir 'Package.appxmanifest'))
$manifest = $manifest.Replace('$targetnametoken$', 'LumiaH264Probe')
if ($manifest -notmatch '<Identity[^>]+ProcessorArchitecture=') {
    $manifest = [regex]::Replace($manifest, '<Identity([^>]*?)/>', '<Identity$1 ProcessorArchitecture="arm" />')
}
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding($false)))

$makePri = 'C:\Program Files (x86)\Windows Kits\8.1\bin\x86\MakePri.exe'
$makeAppx = 'C:\Program Files (x86)\Windows Kits\8.1\bin\x64\MakeAppx.exe'
if (-not (Test-Path -LiteralPath $makePri) -or -not (Test-Path -LiteralPath $makeAppx)) {
    throw 'Windows 8.1 MakePri/MakeAppx were not found. Install the Windows 8.1 SDK tools.'
}

$priConfig = Join-Path $projectDir 'obj\ARM\Release\priconfig.xml'
$config = [IO.File]::ReadAllText($priConfig)
$config = [regex]::Replace($config, 'targetOsVersion="[^"]*"', 'targetOsVersion="6.3.0"')
$config = [regex]::Replace($config, '\s*<qualifier name="Scale"[^>]*/>', '')
$config = [regex]::Replace($config, '\s*<qualifier name="Theme"[^>]*/>', '')
[IO.File]::WriteAllText($priConfig, $config, (New-Object Text.UTF8Encoding($false)))

& $makePri new /pr $projectDir /cf $priConfig /of (Join-Path $layout 'resources.pri') /in $guid /o 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "MakePri failed ($LASTEXITCODE)" }

$outAssets = Join-Path $layout 'Assets'
if (Test-Path -LiteralPath $outAssets) { Remove-Item -LiteralPath $outAssets -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $projectDir 'Assets') -Destination $layout -Recurse -Force

# The phone manifest refers to the unqualified logo names while the source
# project only carries the phone scale variants.
foreach ($pair in @(
    @('StoreLogo.scale-240.png', 'StoreLogo.png'),
    @('Logo.scale-240.png', 'Logo.png'),
    @('SmallLogo.scale-240.png', 'SmallLogo.png'),
    @('WideLogo.scale-240.png', 'WideLogo.png'),
    @('Square71x71Logo.scale-240.png', 'Square71x71Logo.png'))) {
    $variant = Join-Path $outAssets $pair[0]
    if (Test-Path -LiteralPath $variant) {
        Copy-Item -LiteralPath $variant -Destination (Join-Path $outAssets $pair[1]) -Force
    }
}

$dist = Split-Path $appx -Parent
if (-not (Test-Path -LiteralPath $dist)) { New-Item -Type Directory -Path $dist | Out-Null }
& $makeAppx pack /d $layout /p $appx /o 2>&1 | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed ($LASTEXITCODE)" }
Write-Host "Built: $appx"
