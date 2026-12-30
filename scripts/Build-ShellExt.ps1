[CmdletBinding()]
param(
    [string]$OutputDir = ""
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $repoRoot 'NativeShellExt'
$cppFile = Join-Path $srcDir 'MyCoolPlayerShellExt.cpp'
$defFile = Join-Path $srcDir 'MyCoolPlayerShellExt.def'

if (-not $OutputDir) {
    $OutputDir = Join-Path $repoRoot 'MyCoolPlayer\ShellExt'
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$tempBuildDir = 'C:\C\MyCoolPlayerWork\ShellExtBuild'
New-Item -ItemType Directory -Force -Path $tempBuildDir | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found at '$vswhere'."
}

$vsInstall = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsInstall) {
    throw "Visual Studio C++ x64 build tools were not found."
}

$vcvars = Join-Path $vsInstall 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) {
    throw "vcvars64.bat not found at '$vcvars'."
}

$outDll = Join-Path $OutputDir 'MyCoolPlayerShellExt.dll'
$objPath = Join-Path $tempBuildDir 'MyCoolPlayerShellExt.obj'
$libPath = Join-Path $tempBuildDir 'MyCoolPlayerShellExt.lib'
$expPath = Join-Path $tempBuildDir 'MyCoolPlayerShellExt.exp'

$cmdLine = "`"$vcvars`" >nul && cl.exe /nologo /std:c++20 /O2 /MT /LD /EHsc /W4 /WX /DUNICODE /D_UNICODE `"$cppFile`" /Fo`"$objPath`" /Fe`"$outDll`" /link /DEF:`"$defFile`" /IMPLIB:`"$libPath`" /NOLOGO /OPT:REF /OPT:ICF shell32.lib ole32.lib uuid.lib shlwapi.lib user32.lib advapi32.lib gdi32.lib"

& cmd.exe /d /c $cmdLine
if ($LASTEXITCODE -ne 0) {
    throw "cl.exe build failed with exit code $LASTEXITCODE."
}

$info = Get-Item $outDll
$hash = (Get-FileHash -Algorithm SHA256 -Path $outDll).Hash.Substring(0, 12)
Write-Host "Built MyCoolPlayerShellExt.dll successfully: $($info.FullName) ($($info.Length) bytes, sha256=$hash)"
