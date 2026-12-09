#requires -RunAsAdministrator
<#
.SYNOPSIS
    Stop the Adobe Genuine Service, disable Acrobat auto-update, block the
    licence/telemetry endpoints in the hosts file.

.DESCRIPTION
    Patching the binaries turns off the licence check inside the application.
    It does not stop the separate Genuine Platform Service from re-checking and
    popping "sign in / renew". This script removes that second path.

    Every change is idempotent. Run with -Revert to undo the hosts block and
    re-enable the service.

.PARAMETER Revert
    Undo: remove the hosts block, re-enable the Genuine service and the updater.

.EXAMPLE
    .\lockdown.ps1

.EXAMPLE
    .\lockdown.ps1 -Revert
#>
[CmdletBinding()]
param([switch]$Revert)

$ErrorActionPreference = 'Stop'
# The block marker is a wire format: earlier releases already wrote it into
# real hosts files. New installs get the current spelling, and -Revert strips
# either, so a rename never leaves a block that cannot be removed.
$marker        = '# --- adobe-patch-audit adobe block ---'
$legacyMarkers = @('# --- genp-headless adobe block ---')
$allMarkers    = @($marker) + $legacyMarkers
$hosts    = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$entries  = @(
    'genuine.adobe.com', 'genuine.adobe.io', 'ags.adobe.io', 'na1e.services.adobe.com',
    'na1r.services.adobe.com', 'na2r.services.adobe.com', 'lcs-cops.adobe.io',
    'lcs-entitlement.adobe.io', 'lcs-ulecs.adobe.io', 'lm.licenses.adobe.com',
    'lmlicenses.wip4.adobe.com', 'ims-na1.adobelogin.com', 'cc-api-data.adobe.io',
    'telemetry.adobe.io', 'p13n.adobe.io', 'stats.adobe.com', 'ood.opsource.net',
    '3dns.adobe.com', 'adobe-dns.adobe.com', 'adobe-dns-2.adobe.com', 'adobe-dns-3.adobe.com'
)
$armKeys  = @('HKLM:\SOFTWARE\Adobe\Adobe ARM\1.0\ARM',
              'HKLM:\SOFTWARE\WOW6432Node\Adobe\Adobe ARM\1.0\ARM')
$policy   = 'HKLM:\SOFTWARE\Policies\Adobe\Adobe Acrobat\DC\FeatureLockDown\cServices'

function Write-Step($m) { Write-Host "### $m" }

# ---------------------------------------------------------------- hosts
function Get-HostsText {
    if (Test-Path $hosts) { return [IO.File]::ReadAllText($hosts) }
    return ''
}

function Set-HostsBlock {
    $text = Get-HostsText
    foreach ($m in $allMarkers) {
        if ($text -match [regex]::Escape($m)) { Write-Step 'hosts block already present'; return }
    }
    $block = "`r`n$marker`r`n" + (($entries | ForEach-Object { "0.0.0.0 $_" }) -join "`r`n") + "`r`n"
    [IO.File]::AppendAllText($hosts, $block)
    Write-Step "hosts: appended $($entries.Count) entries"
}

function Remove-HostsBlock {
    $text = Get-HostsText
    $removed = 0
    foreach ($m in $allMarkers) {
        if ($text -notmatch [regex]::Escape($m)) { continue }
        $pattern = "(?s)\r?\n" + [regex]::Escape($m) + ".*?(?=\r?\n# |\z)"
        $text = [regex]::Replace($text, $pattern, '')
        $removed++
    }
    if ($removed -eq 0) { Write-Step 'hosts block not present'; return }
    [IO.File]::WriteAllText($hosts, $text)
    Write-Step "hosts: $removed block(s) removed"
}

# ---------------------------------------------------------------- service
$genuine = Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
    Where-Object { $_.PathName -like '*GenuinePlatform*' -or $_.PathName -like '*AdobeGCClient*' }

# ---------------------------------------------------------------- main
if ($Revert) {
    Write-Step 'revert'
    Remove-HostsBlock
    foreach ($svc in $genuine) {
        Set-Service -Name $svc.Name -StartupType Automatic
        Start-Service -Name $svc.Name
        Write-Step "service $($svc.Name) -> Automatic / Started"
    }
    foreach ($k in $armKeys) {
        if (Test-Path $k) {
            New-ItemProperty -Path $k -Name 'Mode' -Value 1 -PropertyType DWord -Force | Out-Null
        }
    }
    if (Test-Path $policy) {
        New-ItemProperty -Path $policy -Name 'bUpdater' -Value 1 -PropertyType DWord -Force | Out-Null
    }
    Write-Step 'revert done'
    return
}

Write-Step 'stopping Adobe Genuine Service'
Get-Process -Name 'gpnotify', 'GenuineCheck', 'gpservice', 'gpsoftmgr', 'gpdrivermgr' -ErrorAction SilentlyContinue |
    Stop-Process -Force
foreach ($svc in $genuine) {
    Stop-Service -Name $svc.Name -Force -ErrorAction SilentlyContinue
    Set-Service  -Name $svc.Name -StartupType Disabled
    Write-Step "service $($svc.Name) -> Stopped / Disabled"
}

Write-Step 'disabling Adobe scheduled tasks'
Get-ScheduledTask -ErrorAction SilentlyContinue |
    Where-Object { $_.TaskName -match 'Adobe|Genuine|AGS' -or $_.TaskPath -match 'Adobe' } |
    ForEach-Object {
        Disable-ScheduledTask -TaskPath $_.TaskPath -TaskName $_.TaskName -ErrorAction SilentlyContinue | Out-Null
        Write-Step "  task $($_.TaskPath)$($_.TaskName)"
    }

Write-Step 'disabling Acrobat auto-update'
foreach ($k in $armKeys) {
    New-Item -Path $k -Force | Out-Null
    foreach ($name in 'Mode', 'iCheck', 'iCheckReader') {
        New-ItemProperty -Path $k -Name $name -Value 0 -PropertyType DWord -Force | Out-Null
    }
    Write-Step "  $k"
}
New-Item -Path $policy -Force | Out-Null
New-ItemProperty -Path $policy -Name 'bUpdater' -Value 0 -PropertyType DWord -Force | Out-Null

Set-HostsBlock
ipconfig /flushdns | Out-Null
Write-Step 'lockdown done'