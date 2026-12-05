# Build the Minecraft downloader as a single .exe using the .NET Framework compiler
# that ships with Windows. No SDK or runtime installation required.
#
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File build.ps1 -SelfTest
#
# This script is ASCII-only on purpose: Windows PowerShell 5.1 reads .ps1 files
# as ANSI unless they carry a BOM.

param(
    [switch]$SelfTest
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root

try {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) {
        $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
    }
    if (-not (Test-Path $csc)) {
        throw "csc.exe not found. This tool needs the .NET Framework 4.x that ships with Windows."
    }

    if (-not (Test-Path "dist")) {
        New-Item -ItemType Directory -Path "dist" | Out-Null
    }

    # All of these assemblies ship with Windows / .NET Framework 4.x.
    $refs = @(
        "/reference:System.dll",
        "/reference:System.Core.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Windows.Forms.dll",
        "/reference:System.Web.Extensions.dll",
        "/reference:System.Net.Http.dll",
        "/reference:System.IO.Compression.dll",
        "/reference:System.IO.Compression.FileSystem.dll"
    )

    $common = @(
        "/nologo",
        "/optimize+",
        "/platform:anycpu",
        "/langversion:5",
        "/utf8output"
    ) + $refs

    $appSources = @(
        "src\Models.cs",
        "src\Downloader.cs",
        "src\Controls.cs",
        "src\FolderPicker.cs",
        "src\MainForm.cs",
        "src\Program.cs"
    )

    # ---- main program ----
    Write-Host "Compiling MinecraftDownloader.exe ..."
    $appArgs = $common + @(
        "/target:winexe",
        "/out:dist\MinecraftDownloader.exe",
        "/win32icon:app.ico",
        "/win32manifest:app.manifest"
    ) + $appSources

    & $csc $appArgs
    if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)" }

    $exe = Get-Item "dist\MinecraftDownloader.exe"
    Write-Host ("  OK  {0}  {1:N0} bytes" -f $exe.FullName, $exe.Length)

    # ---- self test ----
    Write-Host "Compiling selftest.exe ..."
    $testArgs = $common + @(
        "/target:exe",
        "/out:dist\selftest.exe"
    ) + @(
        "src\Models.cs",
        "src\Downloader.cs",
        "tests\SelfTest.cs"
    )

    & $csc $testArgs
    if ($LASTEXITCODE -ne 0) { throw "Self test build failed (exit $LASTEXITCODE)" }

    $testExe = Get-Item "dist\selftest.exe"
    Write-Host ("  OK  {0}  {1:N0} bytes" -f $testExe.FullName, $testExe.Length)

    Write-Host ""
    Write-Host "Build finished."

    if ($SelfTest) {
        Write-Host ""
        Write-Host "Running self test (downloads about 1 MB, never installs or launches the game) ..."
        Write-Host ""
        & "dist\selftest.exe"
        exit $LASTEXITCODE
    }
}
finally {
    Pop-Location
}
