param([switch]$Tests)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler=Join-Path $fx 'csc.exe'
    $refs=@('WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll','System.Xaml.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Windows.Forms.dll') | ForEach-Object { "/reference:$fx\$_" }
    New-Item out -ItemType Directory -Force | Out-Null
    Add-Type -AssemblyName System.Drawing
    $bitmap=New-Object System.Drawing.Bitmap 128,128
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode='AntiAlias'
    $graphics.Clear([Drawing.Color]::FromArgb(27,25,22))
    $pen=New-Object System.Drawing.Pen ([Drawing.Color]::FromArgb(243,180,78)),9
    $pen.StartCap='Round'
    $pen.EndCap='Round'
    $half=8,23,44,31,14
    for ($i=0;$i -lt 5;$i++) { $graphics.DrawLine($pen,(24+20*$i),(64-$half[$i]),(24+20*$i),(64+$half[$i])) }
    $icon=[Drawing.Icon]::FromHandle($bitmap.GetHicon())
    $stream=[IO.File]::Create((Join-Path $PSScriptRoot 'out\drop.ico'))
    try { $icon.Save($stream) } finally { $stream.Dispose(); $icon.Dispose(); $pen.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 /out:out\HidizsDrop.exe /resource:Window.xaml,Window.xaml /win32icon:out\drop.ico @refs Library.cs Transfer.cs Shell.cs
    if($LASTEXITCODE){throw 'EXE compilation failed'}
    if ($Tests) {
        & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /out:out\Smoke.exe /reference:out\HidizsDrop.exe @refs Smoke.cs
        if($LASTEXITCODE){throw 'Test compilation failed'}
        python -I smoke.py
        if($LASTEXITCODE){throw 'Tests failed'}
    }
} finally { Pop-Location }

