param(
    [string]$OutputDir
)

$ErrorActionPreference = "Stop"

$fwDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fwDir "csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    throw "未找到 Windows 内置 .NET Framework C# 编译器：$csc"
}

$repoRoot = $PSScriptRoot
$srcDir = Join-Path $repoRoot "src"
if (-not (Test-Path -LiteralPath (Join-Path $srcDir "Program.cs"))) {
    throw "未找到源码目录：$srcDir"
}

$stageRoot = Join-Path $env:TEMP "futures_basis_widget_build"
if (Test-Path -LiteralPath $stageRoot) {
    Remove-Item -LiteralPath $stageRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null

$localSrc = Join-Path $stageRoot "src"
Copy-Item -LiteralPath $srcDir -Destination $localSrc -Recurse -Force

$iconPath = Join-Path $localSrc "app.ico"
if (-not (Test-Path -LiteralPath $iconPath)) {
    throw "未找到图标文件：$iconPath"
}

$localExe = Join-Path $stageRoot "basis_widget_out.exe"
$wpfDir = Join-Path $fwDir "WPF"
$rspPath = Join-Path $stageRoot "compile.rsp"
$rspLines = @(
    "/nologo"
    "/target:winexe"
    "/optimize+"
    "/utf8output"
    "/platform:anycpu"
    "/win32manifest:`"$(Join-Path $localSrc 'app.manifest')`""
    "/win32icon:`"$iconPath`""
    "/out:`"$localExe`""
    "/r:`"$(Join-Path $fwDir 'System.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Core.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Xml.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Xml.Linq.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Net.Http.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Web.Extensions.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Drawing.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Windows.Forms.dll')`""
    "/r:`"$(Join-Path $fwDir 'System.Xaml.dll')`""
    "/r:`"$(Join-Path $wpfDir 'WindowsBase.dll')`""
    "/r:`"$(Join-Path $wpfDir 'PresentationCore.dll')`""
    "/r:`"$(Join-Path $wpfDir 'PresentationFramework.dll')`""
    "`"$(Join-Path $localSrc 'Models.cs')`""
    "`"$(Join-Path $localSrc 'BasisEngine.cs')`""
    "`"$(Join-Path $localSrc 'DockController.cs')`""
    "`"$(Join-Path $localSrc 'MainWindow.cs')`""
    "`"$(Join-Path $localSrc 'Program.cs')`""
)
Set-Content -LiteralPath $rspPath -Value $rspLines -Encoding UTF8

& $csc "@$rspPath"
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe 编译失败（退出码 $LASTEXITCODE）。"
}

$distOut = if ($OutputDir) { $OutputDir } else { Join-Path $repoRoot "dist" }
New-Item -ItemType Directory -Force -Path $distOut | Out-Null
$targetExe = Join-Path $distOut "贴水看板.exe"
Copy-Item -LiteralPath $localExe -Destination $targetExe -Force

$sizeKb = [Math]::Round((Get-Item -LiteralPath $targetExe).Length / 1024.0, 1)
Write-Output ("BUILD_OK:" + $targetExe + " (" + $sizeKb + " KB)")
