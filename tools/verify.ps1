<#
.SYNOPSIS
    Verify the patched state: binary patch coverage, signature status,
    Genuine service, hosts block, updater setting.

.DESCRIPTION
    Read-only. Prints a table and returns a non-zero exit code when a binary
    still carries unpatched original bytes.

.PARAMETER Root
    Adobe install root. Default: config.ini [Default] Path.

.EXAMPLE
    .\verify.ps1
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$Config
)

$ErrorActionPreference = 'Continue'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $Config) { $Config = Join-Path $repo 'config.ini' }
$tool = Join-Path $repo 'adobe_patch.py'
$py   = if (Get-Command python -ErrorAction SilentlyContinue) { 'python' } else { 'py' }

$problems = 0

Write-Host '== patch coverage'
if (-not (Test-Path $Config)) {
    Write-Host "  config.ini missing - run fetch_config.py first" -ForegroundColor Yellow
    $problems++
} elseif (-not (Test-Path $tool)) {
    Write-Host "  adobe_patch.py missing next to tools/" -ForegroundColor Yellow
    $problems++
} else {
    $args = @($tool, 'scan', '--config', $Config)
    if ($Root) { $args += @('--root', $Root) }
    & $py @args
    if ($LASTEXITCODE -eq 2) {
        Write-Host '  => unpatched original bytes remain' -ForegroundColor Yellow
        $problems++
    } elseif ($LASTEXITCODE -ne 0) {
        $problems++
    }
}

Write-Host ''
Write-Host '== signatures'
$exe = @(
    'C:\Program Files\Adobe\Acrobat DC\Acrobat\Acrobat.dll',
    'C:\Program Files\Adobe\Acrobat DC\Acrobat\acrodistdll.dll',
    'C:\Program Files\Adobe\Acrobat DC\Acrobat\acrotray.exe'
)
foreach ($f in $exe) {
    if (Test-Path $f) {
        $sig = Get-AuthenticodeSignature $f
        Write-Host ("  {0,-20} {1}" -f (Split-Path $f -Leaf), $sig.Status)
    }
}

Write-Host ''
Write-Host '== Genuine service'
$genuine = Get-Service -ErrorAction SilentlyContinue |
    Where-Object { $_.DisplayName -match 'Genuine' -or $_.Name -match 'Genuine' }
if (-not $genuine) {
    Write-Host '  not installed'
} else {
    foreach ($s in $genuine) {
        Write-Host ("  {0,-32} {1} / {2}" -f $s.Name, $s.Status, $s.StartType)
        if ($s.Status -ne 'Stopped') { $problems++ }
    }
}

Write-Host ''
Write-Host '== updater'
foreach ($k in 'HKLM:\SOFTWARE\Adobe\Adobe ARM\1.0\ARM', 'HKLM:\SOFTWARE\WOW6432Node\Adobe\Adobe ARM\1.0\ARM') {
    $v = Get-ItemProperty $k -ErrorAction SilentlyContinue
    if ($v) { Write-Host ("  {0}  Mode={1} iCheck={2}" -f $k, $v.Mode, $v.iCheck) }
}

Write-Host ''
Write-Host '== hosts block'
$hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$count = (Select-String -Path $hosts -Pattern '^0\.0\.0\.0 ' -ErrorAction SilentlyContinue | Measure-Object).Count
Write-Host "  $count null routes"

Write-Host ''
if ($problems -eq 0) {
    Write-Host 'RESULT: clean' -ForegroundColor Green
    exit 0
}
Write-Host "RESULT: $problems issue(s)" -ForegroundColor Yellow
exit 2