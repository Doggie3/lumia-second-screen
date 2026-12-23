[CmdletBinding()]
param()

# Installs the bundled Virtual Display Driver (VDD) as an additional Windows
# display adapter. This script is ASCII-only because Windows PowerShell 5.1
# reads BOM-less script files with the system ANSI code page.

$ErrorActionPreference = 'Stop'
$logPath = Join-Path $env:TEMP 'lumia-vdd-install.log'

function Test-Admin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Admin)) {
    $scriptArg = '"' + $PSCommandPath + '"'
    $argLine = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ' + $scriptArg
    try {
        $child = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') `
            -Verb RunAs -ArgumentList $argLine -WindowStyle Hidden -Wait -PassThru
        exit $child.ExitCode
    }
    catch {
        Write-Output ('LUMIA_VDD_ERROR=' + $_.Exception.Message)
        exit 1223
    }
}

try {
    Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue
    Start-Transcript -LiteralPath $logPath -Force | Out-Null
} catch { }

$exitCode = 1
try {
    if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
        throw 'This bundled driver requires 64-bit Windows (AMD64).'
    }

    $source = $PSScriptRoot
    $dest = 'C:\VirtualDisplayDriver'
    $nef = Join-Path $source 'nefconw.exe'
    foreach ($required in 'MttVDD.cat', 'MttVDD.dll', 'MttVDD.inf', 'vdd_settings.xml', 'nefconw.exe') {
        if (-not (Test-Path -LiteralPath (Join-Path $source $required))) {
            throw ('Missing bundled driver file: ' + $required)
        }
    }

    Write-Output 'Copying driver files and the 720x1280 settings file...'
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    foreach ($file in 'MttVDD.cat', 'MttVDD.dll', 'MttVDD.inf') {
        Copy-Item -LiteralPath (Join-Path $source $file) -Destination (Join-Path $dest $file) -Force
    }
    Copy-Item -LiteralPath (Join-Path $source 'vdd_settings.xml') -Destination (Join-Path $dest 'vdd_settings.xml') -Force

    $catPath = Join-Path $dest 'MttVDD.cat'
    $certs = [System.Security.Cryptography.X509Certificates.X509Certificate2Collection]::new()
    $certs.Import([IO.File]::ReadAllBytes($catPath))
    $signer = $certs | Where-Object { $_.Subject -like 'CN=SignPath Foundation*' } | Select-Object -First 1
    if (-not $signer) { throw 'The SignPath Foundation certificate was not found in the driver catalog.' }
    $trusted = Get-ChildItem 'Cert:\LocalMachine\TrustedPublisher' -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $signer.Thumbprint } | Select-Object -First 1
    if (-not $trusted) {
        Write-Output 'Trusting the SignPath Foundation driver publisher certificate (LocalMachine TrustedPublisher)...'
        $cerPath = Join-Path $env:TEMP 'lumia-vdd-signpath.cer'
        [IO.File]::WriteAllBytes($cerPath, $signer.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
        Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\LocalMachine\TrustedPublisher' | Out-Null
        Remove-Item -LiteralPath $cerPath -ErrorAction SilentlyContinue
    }

    $hwid = 'Root\MttVDD'
    $displayRoot = 'HKLM:\SYSTEM\CurrentControlSet\Enum\ROOT\DISPLAY'
    $existing = $null
    if (Test-Path $displayRoot) {
        $existing = Get-ChildItem $displayRoot -ErrorAction SilentlyContinue |
            ForEach-Object { Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue } |
            Where-Object { @($_.HardwareID) -contains $hwid } | Select-Object -First 1
    }
    $hasNode = $null -ne $existing

    $infPath = Join-Path $dest 'MttVDD.inf'
    $classGuid = '{4d36e968-e325-11ce-bfc1-08002be10318}'

    Write-Output 'Installing the driver package...'
    $stage = Start-Process -FilePath $nef -ArgumentList @('--install-driver', '--inf-path', $infPath) -WindowStyle Hidden -Wait -PassThru
    Write-Output ('stage exit=' + $stage.ExitCode)

    if (-not $hasNode) {
        Write-Output 'Creating the Root\MttVDD virtual display device...'
        $create = Start-Process -FilePath $nef -ArgumentList @('--create-device-node', '--hardware-id', $hwid, '--class-name', 'Display', '--class-guid', $classGuid) -WindowStyle Hidden -Wait -PassThru
        Write-Output ('create exit=' + $create.ExitCode)
    } else {
        Write-Output 'Existing Root\MttVDD device node found; reusing it.'
    }
    Start-Sleep -Seconds 2

    Write-Output 'Binding the driver to the virtual display device...'
    $bind = Start-Process -FilePath $nef -ArgumentList @('--install-driver', '--inf-path', $infPath) -WindowStyle Hidden -Wait -PassThru
    Write-Output ('bind exit=' + $bind.ExitCode)

    $device = $null
    for ($i = 0; $i -lt 40; $i++) {
        $device = Get-CimInstance Win32_PnPEntity -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -eq 'Virtual Display Driver' } | Select-Object -First 1
        if ($device -and $device.ConfigManagerErrorCode -eq 0 -and $device.Status -eq 'OK') { break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $device) {
        throw 'The Virtual Display Driver device was not found after installation.'
    }
    Write-Output ('device: ' + $device.DeviceID + ' status=' + $device.Status + ' code=' + $device.ConfigManagerErrorCode)
    if ($device.ConfigManagerErrorCode -ne 0 -or $device.Status -ne 'OK') {
        throw ('The Virtual Display Driver device is not healthy (code ' + $device.ConfigManagerErrorCode + ').')
    }

    Write-Output 'LUMIA_VDD_OK'
    $exitCode = 0
}
catch {
    $message = $_.Exception.Message
    if ($message) { $message = $message.Replace("`r", ' ').Replace("`n", ' ') }
    Write-Output ('LUMIA_VDD_ERROR=' + $message)
    $exitCode = 1
}
finally {
    try { Stop-Transcript | Out-Null } catch { }
}
exit $exitCode
