param(
    [Parameter(Mandatory = $true)][string]$DeviceName,
    [Parameter(Mandatory = $true)][ValidateRange(100, 250)][int]$Scale
)

$ErrorActionPreference = 'Stop'
try {
    # This VDD reports MaxScale=100, so Windows records DPI changes but keeps
    # rendering at 96 DPI. Emulate the zoom with a smaller real mode instead:
    # the host then scales that mode back up to 720x1280 for the phone.
    $modes = @{
        100 = @(720, 1280)
        125 = @(576, 1024)
        150 = @(480, 853)
        175 = @(411, 731)
        200 = @(360, 640)
    }
    if (-not $modes.ContainsKey($Scale)) { throw ('Unsupported zoom: ' + $Scale + '%') }
    $width = [int]$modes[$Scale][0]
    $height = [int]$modes[$Scale][1]

    $modulePath = Join-Path $PSScriptRoot 'DisplayConfig\DisplayConfig.psd1'
    Import-Module $modulePath -Force
    $display = Get-DisplayInfo | Where-Object { $_.GdiDeviceName -eq $DeviceName } | Select-Object -First 1
    if (-not $display) { throw ('Display not found: ' + $DeviceName) }
    Set-DisplayResolution -DisplayId $display.DisplayId -Width $width -Height $height -ErrorAction Stop
    Start-Sleep -Milliseconds 500
    $after = Get-DisplayInfo -DisplayId $display.DisplayId | Select-Object -First 1
    $expectedMode = [string]$width + 'x' + [string]$height
    if (-not $after -or -not ([string]$after.Mode).StartsWith($expectedMode)) {
        throw ('Resolution did not stick (now ' + $(if ($after) { $after.Mode } else { 'missing' }) + ').')
    }
    Write-Output ('LUMIA_SCALE_OK=' + $display.DisplayId + ':' + $expectedMode + ':' + $Scale)
    exit 0
}
catch {
    Write-Output ('LUMIA_SCALE_ERROR=' + $_.Exception.Message)
    exit 1
}
