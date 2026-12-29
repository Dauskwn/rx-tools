# 公开版每个仓库只构建一个版别。
param(
    [Parameter(Mandatory=$true)][string]$ver,
    [ValidateSet('Admin','Player')][string]$Edition = 'Player'
)
$ErrorActionPreference = 'Stop'
if ($Edition -ne 'Player') { throw '请在对应版别的仓库中升版。' }
if ($ver -notmatch '^[0-9]+\.[0-9]+(\.[0-9]+)?$') { throw '示例版本号为 1.7 或 1.7.5' }
if ($ver.Split('.').Count -eq 2) { $ver += '.0' }
foreach ($part in $ver.Split('.')) {
    if ([int]$part -gt 65534) { throw '版本分段不能超过 65534' }
}
$root = Split-Path $PSScriptRoot -Parent
$core = Join-Path $root 'src/Core/AppInfo.cs'
$program = Join-Path $root 'build/program.cs'
function Set-VersionField([string]$text, [string]$pattern, [string]$value) {
    if ([regex]::Matches($text,$pattern).Count -ne 1) { throw "版本字段缺失或重复 $pattern" }
    return [regex]::Replace($text,$pattern,('${1}' + $value + '"'))
}
$info = [IO.File]::ReadAllText($core)
$info = Set-VersionField $info '(APP_VERSION\s*=\s*"V)[\d.]+"' $ver
$info = Set-VersionField $info '(APP_VERSION_NUM\s*=\s*")[\d.]+"' $ver
$info = Set-VersionField $info '(APP_BUILD_DATE\s*=\s*")[\d-]+"' (Get-Date -Format yyyy-MM-dd)
$entry = [IO.File]::ReadAllText($program)
foreach ($field in 'AssemblyVersion','AssemblyFileVersion') {
    $entry = Set-VersionField $entry ('(' + $field + '\(")[\d.]+"') "$ver.0"
}
$utf8 = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText($core,$info,$utf8)
[IO.File]::WriteAllText($program,$entry,$utf8)
[IO.File]::WriteAllText((Join-Path $root 'VERSION'),$ver + [Environment]::NewLine,$utf8)
Write-Output "$Edition V$ver"
