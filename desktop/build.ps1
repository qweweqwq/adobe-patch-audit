param([switch]$Test, [switch]$TestsOnly)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$dest = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Push-Location $PSScriptRoot
try {
    $options = @('/nologo','/optimize+','/codepage:65001','/platform:x64','/r:System.Runtime.Serialization.dll','/r:System.Xml.dll')
    if ($Test -or $TestsOnly) {
        & $csc @options /out:bin\Tests.exe FileStore.cs Tests.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
        & .\bin\Tests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
    }
    if (!$TestsOnly) {
        $options += @("/lib:$fx\WPF",'/r:PresentationCore.dll','/r:PresentationFramework.dll','/r:WindowsBase.dll','/r:System.Xaml.dll')
        & $csc @options /target:winexe /out:bin\AdobePatchAudit.exe /win32icon:app.ico /win32manifest:app.manifest /resource:Main.xaml,Main.xaml FileStore.cs App.cs
        if ($LASTEXITCODE -ne 0) { throw 'Desktop compilation failed' }
        Write-Output (Join-Path $dest 'AdobePatchAudit.exe')
    }
} finally {
    Pop-Location
}
