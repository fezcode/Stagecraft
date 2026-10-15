param(
  [ValidateSet('win-x64')]
  [string]$Rid       = "win-x64",
  [string]$Config    = "Release",
  [string]$ForgeDir  = "..\Forge",
  [switch]$SkipBuild,
  # Superseded installers are published on GitHub Releases, so the build prunes them and dist/installer
  # holds the current Setup plus its logs. Pass this to keep an older Setup that has not been released yet.
  [switch]$KeepOldInstallers
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
. (Join-Path $PSScriptRoot 'version.ps1')
$versions = Test-Consistent $PSScriptRoot $null
if (-not $versions.AllOk) { throw 'Version mismatch; run version.ps1 before packaging.' }
$version = $versions.Target

$forgeRoot   = Resolve-Path $ForgeDir
$forgeGui    = Join-Path $forgeRoot "build\forge.exe"
$forgeSrc    = Join-Path $forgeRoot "cmd\forge"
$uninstaller = Join-Path $forgeRoot "build\uninstall.exe"
$distRid     = Join-Path $PSScriptRoot "dist\$Rid"
$outDir      = Join-Path $PSScriptRoot "dist\installer"
$logDir      = Join-Path $outDir "logs"
$setupPath   = Join-Path $outDir "Stagecraft-Setup-$version.exe"

function Assert-GuiExecutable([string] $Path) {
    $stream = [IO.File]::OpenRead($Path)
    $reader = New-Object IO.BinaryReader($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw "Invalid executable: $Path" }
        $stream.Position = 0x3C
        $peOffset = $reader.ReadInt32()
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x4550) { throw "Invalid PE header: $Path" }
        $stream.Position = $peOffset + 24 + 68
        if ($reader.ReadUInt16() -ne 2) {
            throw "Expected a GUI executable: $Path. Build Forge with gobake build (windowsgui subsystem)."
        }
    } finally { $reader.Dispose() }
}

if (-not $SkipBuild) {
    Write-Host "[1/4] Building Stagecraft ($Rid, $Config)..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "build.ps1") -Rid $Rid -Config $Config
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed (exit $LASTEXITCODE)" }
} else {
    Write-Host "[1/4] Skipping rebuild (-SkipBuild)" -ForegroundColor DarkGray
}

Write-Host "`n[2/4] Checking the published payload..." -ForegroundColor Cyan
foreach ($relative in @('stagecraft.exe', 'stagecraft.dll', 'app.ico', 'LICENSE.txt')) {
    if (-not (Test-Path -LiteralPath (Join-Path $distRid $relative))) {
        throw "Missing payload: $relative. Run build.ps1 first."
    }
}
$binaryVersion = (Get-Item -LiteralPath (Join-Path $distRid 'stagecraft.dll')).VersionInfo.FileVersion
if ($binaryVersion -ne "$version.0") {
    throw "Published stagecraft is $binaryVersion but Forge expects $version. Run build.ps1 first."
}

Write-Host "`n[3/4] Ensuring GUI-subsystem forge.exe..." -ForegroundColor Cyan
if (-not (Test-Path $uninstaller)) {
    throw "Missing $uninstaller. Run 'gobake build' in $forgeRoot first."
}
$needBuild = -not (Test-Path $forgeGui)
if (-not $needBuild) {
    $srcLatest = (Get-ChildItem $forgeSrc -Recurse -Filter *.go |
                  Sort-Object LastWriteTime -Descending |
                  Select-Object -First 1).LastWriteTime
    if ((Get-Item $forgeGui).LastWriteTime -lt $srcLatest) { $needBuild = $true }
}
if ($needBuild) {
    Write-Host "  building $forgeGui..." -ForegroundColor DarkGray
    Push-Location $forgeRoot
    try {
        go build -tags "desktop,production" -ldflags "-H windowsgui -X main.Version=local-gui" -o build\forge.exe ./cmd/forge/
        if ($LASTEXITCODE -ne 0) { throw "go build forge.exe failed (exit $LASTEXITCODE)" }
    } finally { Pop-Location }
} else {
    Write-Host "  up to date: $forgeGui" -ForegroundColor DarkGray
}
Assert-GuiExecutable $forgeGui
Assert-GuiExecutable $uninstaller

Write-Host "`n[4/4] Building Setup.exe..." -ForegroundColor Cyan

# forge.exe is a GUI-subsystem binary, so $LASTEXITCODE is not propagated
# through PowerShell's call operator. Use Start-Process -Wait -PassThru instead.
function Invoke-Forge {
    param([string[]]$ForgeArgs)
    # Start-Process joins arguments into one Windows command line. Quote paths,
    # including trailing backslashes, so checkouts with spaces work in PS 5.1.
    $quoted = @($ForgeArgs | ForEach-Object {
        if ($_ -match '["\r\n]') { throw 'Invalid Forge argument.' }
        '"' + ($_ -replace '(\\+)$', '$1$1') + '"'
    })
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
    $stdout = Join-Path $logDir "forge-$($ForgeArgs[0]).stdout.log"
    $stderr = Join-Path $logDir "forge-$($ForgeArgs[0]).stderr.log"
    $p = Start-Process -FilePath $forgeGui -ArgumentList $quoted -WorkingDirectory $PSScriptRoot -Wait -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    if (Test-Path -LiteralPath $stdout) { Get-Content -LiteralPath $stdout | Write-Host }
    if ($p.ExitCode -ne 0) {
        $detail = Get-Content -LiteralPath $stderr -Raw
        throw "forge $($ForgeArgs -join ' ') failed (exit $($p.ExitCode)): $detail"
    }
    if ((Get-Item -LiteralPath $stderr).Length) { Write-Warning (Get-Content -LiteralPath $stderr -Raw) }
}

Invoke-Forge @("validate", "forge.toml")
# Remove only this version's old installer, so a failed build cannot look successful.
if (Test-Path -LiteralPath $setupPath) { Remove-Item -LiteralPath $setupPath -Force }
Invoke-Forge @("build", "--out", $outDir)

if (-not (Test-Path -LiteralPath $setupPath)) { throw "Expected installer missing after build: $setupPath" }
$setup = Get-Item -LiteralPath $setupPath

# Verify PE subsystem is GUI (2) — guards against the console-window regression.
Assert-GuiExecutable $setup.FullName

# Only now that this build is verified: drop the installers it supersedes. Each one was published as its
# own GitHub release, so keeping them here only grows dist/ by ~150 MB a time. Logs stay under logs/.
$superseded = @(Get-ChildItem -LiteralPath $outDir -Filter 'Stagecraft-Setup-*.exe' -File -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -ne $setup.FullName })
if ($superseded.Count -and -not $KeepOldInstallers) {
    foreach ($old in $superseded) {
        Remove-Item -LiteralPath $old.FullName -Force
        Write-Host "  pruned:    $($old.Name)" -ForegroundColor DarkGray
    }
} elseif ($superseded.Count) {
    Write-Host "  kept:      $($superseded.Count) superseded installer(s) (-KeepOldInstallers)" -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "Done. Output: $($setup.FullName)" -ForegroundColor Green
Write-Host ("  size:      {0} MB" -f [math]::Round($setup.Length/1MB,1))
Write-Host '  subsystem: GUI'
Write-Host "  version:   $version"
Write-Host "  SHA256:    $((Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash)"
