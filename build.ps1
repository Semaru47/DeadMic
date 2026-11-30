$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$src = $PSScriptRoot
$out = Join-Path $src 'DeadMic.exe'
$ico = Join-Path $src 'app.ico'

# --- uygulama simgesi (PNG gömülü .ico, 16-256 px) ---
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $sizes = 16, 24, 32, 48, 64, 256
    $pngs = foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.Clear([System.Drawing.Color]::Transparent)
        $k = $s / 32.0
        $r = [Math]::Max(2, 7 * $k)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc(0, 0, 2*$r, 2*$r, 180, 90); $path.AddArc($s-2*$r-1, 0, 2*$r, 2*$r, 270, 90)
        $path.AddArc($s-2*$r-1, $s-2*$r-1, 2*$r, 2*$r, 0, 90); $path.AddArc(0, $s-2*$r-1, 2*$r, 2*$r, 90, 90); $path.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 24, 24, 26))), $path)
        $amber = [System.Drawing.Color]::FromArgb(255, 240, 168, 65)
        $b = New-Object System.Drawing.SolidBrush $amber
        $cap = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cap.AddArc(12*$k, 5*$k, 8*$k, 8*$k, 180, 180); $cap.AddArc(12*$k, 11*$k, 8*$k, 8*$k, 0, 180); $cap.CloseFigure()
        $g.FillPath($b, $cap)
        $p = New-Object System.Drawing.Pen $amber, ([Math]::Max(1.2, 2.2*$k))
        $g.DrawArc($p, 8.5*$k, 9*$k, 15*$k, 14*$k, 0, 180)
        $g.DrawLine($p, 16*$k, 23*$k, 16*$k, 27*$k)
        $g.DrawLine($p, 11.5*$k, 27*$k, 20.5*$k, 27*$k)
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        ,$ms.ToArray()
    }
    $fs = [System.IO.File]::Create($ico); $w = New-Object System.IO.BinaryWriter $fs
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $len = $pngs[$i].Length
        $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
        $w.Write([byte]0); $w.Write([byte]0); $w.Write([UInt16]1); $w.Write([UInt16]32)
        $w.Write([UInt32]$len); $w.Write([UInt32]$offset); $offset += $len
    }
    foreach ($p in $pngs) { $w.Write($p) }
    $w.Close()
}

# --- derleme ---
$files = 'App.cs', 'Audio.cs', 'SettingsUi.cs', 'Hooks.cs', 'Analyzer.cs', 'Features.cs', 'Extras.cs', 'Logo.cs', 'Lang.cs', 'LangTable.cs', 'SelfTest.cs' | ForEach-Object { Join-Path $src $_ }
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$out" "/win32icon:$ico" `
    "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Security.dll /r:System.Web.Extensions.dll `
    "/resource:$src\ui.xaml,ui.xaml" "/resource:$src\fonts\Yellowtail-Regular.ttf,Yellowtail-Regular.ttf" `
    $files
if ($LASTEXITCODE -ne 0) { throw "derleme basarisiz" }
"OK -> $out"

# --- kurulum programı (panel exe'si içine gömülü) ---
$ver = (Get-Item $out).VersionInfo
$dist = Join-Path $src 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$setup = Join-Path $dist ("DeadMic-Setup-{0}.{1}.{2}.exe" -f $ver.FileMajorPart, $ver.FileMinorPart, $ver.FileBuildPart)
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$setup" "/win32icon:$ico" "/win32manifest:$src\setup\setup.manifest" `
    "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Core.dll `
    "/resource:$out,app.exe" "/resource:$src\fonts\Yellowtail-Regular.ttf,Yellowtail-Regular.ttf" `
    (Join-Path $src 'setup\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw "kurulum derlemesi basarisiz" }
"KURULUM -> $setup"

# --- kuruluysa kurulu kopyayı güncelle ---
$installed = Join-Path $env:LOCALAPPDATA 'Programs\DeadMic\DeadMic.exe'
if (Test-Path $installed) {
    $running = Get-Process 'DeadMic' -ErrorAction SilentlyContinue
    if ($running) { & $out --quit; Start-Sleep -Milliseconds 1500 }
    Copy-Item $out $installed -Force
    "Kurulu kopya guncellendi -> $installed"
    if ($running) { Start-Process $installed; "Yeniden baslatildi." }
}
