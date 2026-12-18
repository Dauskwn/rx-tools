param(
    [string]$OutName = "",   # 可选：指定产物文件名（默认 Admin=dist\Rx工具箱.exe，Player=dist\player\Rx工具箱.exe）
    [ValidateSet("Admin", "Player")]
    [string]$Edition = "Player"
)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$isAdmin = $false

$verFile = Join-Path $root "VERSION"
if (-not (Test-Path $verFile)) { throw "找不到 VERSION" }
$verFull = (Get-Content $verFile -Raw).Trim()
$verShort = ($verFull -split '\.')[0..1] -join '.'

$csc = $null
foreach ($c in @(
        "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
        "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe")) {
    if (Test-Path $c) { $csc = $c; break }
}
if (-not $csc) { throw "未找到 csc.exe" }

$srcDir = Join-Path $root 'src'
$manifest = Get-Content (Join-Path $PSScriptRoot 'sources.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$all = @($manifest.shared) + @($manifest.admin) + @($manifest.player)
$actual = @(Get-ChildItem $srcDir -Recurse -File -Filter *.cs | ForEach-Object {
    [IO.Path]::GetRelativePath($srcDir, $_.FullName).Replace('\','/')
})
$diff = Compare-Object $actual $all -CaseSensitive
if ($diff) { throw "源码清单不一致，请更新 build/sources.json：$($diff.InputObject -join ', ')" }
$srcFiles = @((@($manifest.shared) + @($manifest.$Edition)) | Sort-Object | ForEach-Object { Join-Path $srcDir $_ })
$prog = Join-Path $root "build\program.cs"
$icon = Join-Path $root "rx.ico"

# 数据改成运行时读 phrases.json，不再需要 data.cs

$dist = Join-Path $root "dist"
$outDir = $dist
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$args0 = @(
    "/nologo", "/target:winexe", "/platform:x64", "/optimize+", "/utf8output",
    "/r:System.dll", "/r:System.Core.dll", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll"
)
$args0 += "/r:System.Security.dll"
$args0 += "/r:System.IO.Compression.dll"
if (Test-Path $icon) { $args0 += "/win32icon:$icon" }

# 使用指南里的两张示意图（仅管理版嵌进 exe；公开玩家版不含服务器列表与 IP 截图）
if ($isAdmin) {
    $imgSrv = Join-Path $root "img\guide_srv.jpg"
    $imgIp = Join-Path $root "img\guide_ip.png"
    if (Test-Path $imgSrv) { $args0 += "/resource:$imgSrv,guide_srv.jpg" }
    if (Test-Path $imgIp) { $args0 += "/resource:$imgIp,guide_ip.png" }
}

# 自定义页内置静态图样例（管理版与玩家版共用，约 23 KB）
$imgSampleStatic = Join-Path $root "img\sample_qucusi.jpg"
$args0 += "/resource:$(Join-Path $root 'img\rxsend-logo.png'),rxsend-logo.png"
foreach ($shot in 'room3-off','room3-nvrestored','lamp3-off','lamp3-nv') {
    $args0 += "/resource:$(Join-Path $root "img\filter-$shot.jpg"),filter-$shot.jpg"
}
foreach ($sound in 'gura-a','mc-levelup','steel-pipe') {
    $args0 += "/resource:$(Join-Path $root "sfx\$sound.wav"),$sound.wav"
}
if (Test-Path $imgSampleStatic) { $args0 += "/resource:$imgSampleStatic,sample_qucusi.jpg" }

# Windows OCR（0 体积，已移除废弃的 UIAutomation WPF 依赖）
$winmd = "C:\Windows\System32\WinMetadata"
$wrGac = "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Runtime.WindowsRuntime\v4.0_4.0.0.0__b77a5c561934e089\System.Runtime.WindowsRuntime.dll"
if (Test-Path $winmd) {
    foreach ($m in @("Windows.Media.winmd", "Windows.Foundation.winmd", "Windows.Graphics.winmd", "Windows.Storage.winmd", "Windows.Globalization.winmd")) {
        $f = Join-Path $winmd $m
        if (Test-Path $f) { $args0 += "/r:" + $f }
    }
    $coreRt = Join-Path (Split-Path $csc -Parent) "System.Runtime.dll"
    $interopRt = Join-Path (Split-Path $csc -Parent) "System.Runtime.InteropServices.WindowsRuntime.dll"
    $args0 += "/r:$interopRt"
    if (Test-Path $coreRt) { $args0 += "/r:" + $coreRt }
    if (Test-Path $wrGac) { $args0 += "/r:" + $wrGac }
}

if ($OutName -and $OutName.Trim().Length -gt 0) {
    $out = Join-Path $outDir $OutName
} else {
    $out = Join-Path $outDir "Rx工具箱.exe"
}
$defineArg = if ($isAdmin) { "/define:ADMIN_EDITION" } else { "/define:PLAYER_EDITION" }
& $csc ($args0 + @($defineArg, "/out:$out", $prog) + $srcFiles)
if ($LASTEXITCODE -ne 0) { throw "编译失败 (exit $LASTEXITCODE)" }

Write-Output ""
Write-Output ("  产物（" + $Edition + "）：")
Get-ChildItem $outDir -Filter *.exe | ForEach-Object {
    "    {0}  {1:N0} KB" -f $_.Name, ($_.Length / 1KB)
}
