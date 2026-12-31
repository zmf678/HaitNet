# 编译 Windows 桌面版（单文件 exe，依赖系统自带 .NET Framework 4.8）
param([switch]$Test)
$ErrorActionPreference = "Stop"

$framework = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$metadata = Join-Path $env:WINDIR "System32\WinMetadata"
$csc = Join-Path $framework "csc.exe"
if (-not (Test-Path $csc)) { throw "找不到 csc.exe，请确认系统已安装 .NET Framework 4.8" }

$root = $PSScriptRoot
$src  = Join-Path $root "src"
$out  = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $out | Out-Null

$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }
if ($files.Count -eq 0) { throw "src 目录下没有 .cs 文件" }

$refs = @(
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Xml.dll",
    "/r:$framework\System.Runtime.dll",
    "/r:$framework\System.Runtime.WindowsRuntime.dll",
    "/r:$metadata\Windows.Foundation.winmd",
    "/r:$metadata\Windows.Networking.winmd",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Security.dll",
    "/r:System.Web.Extensions.dll"
)

$args = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/codepage:65001",
    "/win32icon:$root\app.ico",
    "/out:$out\HaitNet.exe"
) + $refs + $files

& $csc $args
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$exe = Get-Item "$out\HaitNet.exe"
Write-Host ("编译成功: {0}  ({1:N0} 字节)" -f $exe.FullName, $exe.Length) -ForegroundColor Green

if ($Test) {
    $checks = Join-Path $out "RecoveryChecks.exe"
    $testArgs = @("/nologo", "/target:exe", "/codepage:65001", "/main:HaitNet.RecoveryChecks",
        "/out:$checks") + $refs + $files + @("$root\tests\RecoveryChecks.cs")
    & $csc $testArgs
    if ($LASTEXITCODE -ne 0) { throw "Recovery checks compilation failed" }
    & $checks
    if ($LASTEXITCODE -ne 0) { throw "Recovery checks failed" }
}
