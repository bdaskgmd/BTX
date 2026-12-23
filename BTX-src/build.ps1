param(
    [string]$Configuration = "Release",
    [switch]$CopyToRoot
)
$ErrorActionPreference = "Stop"
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $src

# Generate multi-size app icon (Aero glossy cobalt + white robot eyes)
Add-Type -AssemblyName System.Drawing
$iconPath = Join-Path $src "app.ico"
$bmp = New-Object System.Drawing.Bitmap 64,64
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddArc(4,4,22,22,180,90); $path.AddArc(38,4,22,22,270,90); $path.AddArc(38,38,22,22,0,90); $path.AddArc(4,38,22,22,90,90); $path.CloseFigure()
$rect = New-Object System.Drawing.Rectangle 4,4,56,56
$brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect,([System.Drawing.Color]::FromArgb(72,142,240)),([System.Drawing.Color]::FromArgb(28,74,176)),90
$g.FillPath($brush,$path)
$hl = New-Object System.Drawing.Drawing2D.GraphicsPath
$hl.AddArc(7,7,18,18,180,90); $hl.AddArc(39,7,18,18,270,90); $hl.AddLine(57,26,7,26); $hl.CloseFigure()
$hb = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Rectangle]::new(7,7,50,20)),([System.Drawing.Color]::FromArgb(150,255,255,255)),([System.Drawing.Color]::FromArgb(20,255,255,255)),90
$g.FillPath($hb,$hl)
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(18,52,128)),2
$g.DrawPath($pen,$path)
$wb = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$g.FillEllipse($wb,19,24,9,14)
$g.FillEllipse($wb,36,24,9,14)
$hIcon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hIcon)
$fs = [System.IO.File]::Create($iconPath)
$icon.Save($fs)
$fs.Close()
$g.Dispose(); $bmp.Dispose()

$msbuild = "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
if (-not (Test-Path $msbuild)) {
    $msbuild = (Get-ChildItem "C:\Program Files*\Microsoft Visual Studio" -Filter MSBuild.exe -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.FullName -like "*Current\Bin\MSBuild.exe" } | Select-Object -First 1 -ExpandProperty FullName)
}
if (-not $msbuild) { throw "MSBuild not found." }
$ErrorActionPreference = "Continue"
$logPath = Join-Path $src "build.log"
& $msbuild (Join-Path $src "BTX.csproj") /t:Rebuild /p:Configuration=$Configuration /v:minimal /nologo "/fl" "/flp:logfile=$logPath;encoding=utf-8"
$code = $LASTEXITCODE
if ($code -ne 0) {
    Get-Content $logPath | Where-Object { $_ -match "error CS" } | ForEach-Object -Begin { $i = 0 } -Process { if ($i -lt 40) { Write-Host $_; $i++ } }
    throw "Build failed with exit code $code"
}


$built = Join-Path $src "bin\$Configuration\BTX.exe"
if ($CopyToRoot) {
    Copy-Item -LiteralPath $built -Destination (Join-Path $root "BTX.exe") -Force
    Write-Host "Built and copied to $root\BTX.exe"
} else {
    Write-Host "Built: $built"
}
