param(
    [Parameter(Mandatory = $true)][ValidateSet('enable', 'disable')][string]$Action
)

$ErrorActionPreference = 'Stop'
try {
    Import-Module (Join-Path $PSScriptRoot 'DisplayConfig\DisplayConfig.psd1') -Force
    $display = Get-DisplayInfo | Where-Object { $_.DisplayName -eq 'VDD by MTT' } | Select-Object -First 1
    if (-not $display) {
        Write-Output 'LUMIA_VDD_POWER=absent'
        exit 0
    }

    if ($Action -eq 'disable') {
        if ($display.Active) {
            Disable-Display -DisplayId $display.DisplayId -ErrorAction Stop
        }
        Write-Output ('LUMIA_VDD_POWER=disabled:' + $display.DisplayId)
        exit 0
    }

    if (-not $display.Active) {
        Enable-Display -DisplayId $display.DisplayId -ErrorAction Stop
    }
    $active = $false
    for ($i = 0; $i -lt 30; $i++) {
        $current = Get-DisplayInfo | Where-Object { $_.DisplayId -eq $display.DisplayId } | Select-Object -First 1
        if ($current -and $current.Active) { $active = $true; break }
        Start-Sleep -Milliseconds 100
    }
    if (-not $active) { throw 'VDD display did not become active.' }
    Write-Output ('LUMIA_VDD_POWER=enabled:' + $display.DisplayId + ':' + $current.GdiDeviceName)
    exit 0
}
catch {
    Write-Output ('LUMIA_VDD_POWER_ERROR=' + $_.Exception.Message)
    exit 1
}
