# Optimizer build script - compiles src\*.cs into Optimizer.exe with the built-in .NET Framework 4.x compiler.
# No SDK, NuGet or runtime install needed on Windows 10/11.
param(
    [switch]$NoIcon,
    [switch]$Run,
    [string]$OutFile = ""
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$fx   = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpf  = Join-Path $fx "WPF"
$csc  = Join-Path $fx "csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

$icon = Join-Path $root "assets\icon.ico"
if (-not $NoIcon -and -not (Test-Path $icon)) {
    & (Join-Path $root "tools\make-icon.ps1")
}
if (-not (Test-Path $icon)) { throw "Missing $icon" }

$srcs = @(Get-ChildItem (Join-Path $root "src") -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName })
if ($srcs.Count -eq 0) { throw "No source files in src\" }

$refs = @(
    (Join-Path $fx "System.dll"),
    (Join-Path $fx "System.Core.dll"),
    (Join-Path $fx "System.Drawing.dll"),
    (Join-Path $fx "System.Windows.Forms.dll"),
    (Join-Path $fx "System.Management.dll"),
    (Join-Path $wpf "PresentationFramework.dll"),
    (Join-Path $wpf "PresentationCore.dll"),
    (Join-Path $wpf "WindowsBase.dll"),
    (Join-Path $fx "System.Xaml.dll")
)
foreach ($r in $refs) { if (-not (Test-Path $r)) { throw "Missing reference: $r" } }

if ($OutFile -ne "") { $out = $OutFile } else { $out = Join-Path $root "Optimizer.exe" }
$rsp = Join-Path $env:TEMP "optimizer-build.rsp"
$lines = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/codepage:65001",
    "/warn:4",
    "/nowarn:414,169,67",
    "/out:`"$out`"",
    "/win32icon:`"$icon`"",
    "/win32manifest:`"$(Join-Path $root 'app.manifest')`""
)
foreach ($r in $refs) { $lines += "/r:`"$r`"" }
foreach ($s in $srcs) { $lines += "`"$s`"" }
Set-Content -Path $rsp -Value $lines -Encoding Unicode

& $csc /noconfig "@$rsp"
if ($LASTEXITCODE -ne 0) { throw "Compile failed (exit $LASTEXITCODE)" }
$size = [Math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host "Built $out ($size KB)"
if ($Run) { & $out }
