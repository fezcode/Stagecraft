param(
  [ValidatePattern('^win-(x64|arm64)$')]
  [string]$Rid = "win-x64",
  [string]$Config = "Release",
  [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

. (Join-Path $PSScriptRoot 'version.ps1')
if (-not (Show-Report $PSScriptRoot $null)) { throw 'Version mismatch; run version.ps1 -Set x.y.z.' }

# Clean only this build's payload, preserving installers.
function Reset-BuildDirectory([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $boundary = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'dist')) + [IO.Path]::DirectorySeparatorChar
    if (-not $full.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean outside dist: $full"
    }
    if (Test-Path -LiteralPath $full) {
        $items = @((Get-Item -LiteralPath $full)) + @(Get-ChildItem -LiteralPath $full -Recurse -Force)
        if ($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
            throw "Refusing to clean a build directory containing links: $full"
        }
        Remove-Item -LiteralPath $full -Recurse -Force
    }
    New-Item -ItemType Directory -Path $full -Force | Out-Null
}

Write-Host "Building solution ($Config)..." -ForegroundColor Cyan
dotnet build -c $Config --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host "`nRunning tests (excluding Category=RealScreen, which moves the real mouse)..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'tools/test-version-script.ps1')
    if ($LASTEXITCODE -ne 0) { Write-Host "VERSION SCRIPT TEST FAILED - not publishing." -ForegroundColor Red; exit 1 }
    dotnet test -c $Config --nologo --no-build --filter "Category!=RealScreen"
    if ($LASTEXITCODE -ne 0) { Write-Host "TESTS FAILED - not publishing." -ForegroundColor Red; exit $LASTEXITCODE }
} else {
    Write-Host "`nSkipping tests (-SkipTests)" -ForegroundColor DarkGray
}

Write-Host "`nPublishing stagecraft and Stagecraft.Studio for $Rid..." -ForegroundColor Cyan
$pubDir = Join-Path $PSScriptRoot "dist\$Rid"
$exe = Join-Path $pubDir 'stagecraft.exe'
$studioExe = Join-Path $pubDir 'Stagecraft.Studio.exe'
# Only the copy being replaced needs to exit. Other installed copies stay running.
$running = @(Get-Process -Name stagecraft, Stagecraft.Studio -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -or $_.Path -eq $studioExe })
if ($running.Count) {
    Write-Host "Stopping $($running.Count) Stagecraft process(es) running from $pubDir. A recording in progress from this copy is aborted." -ForegroundColor Yellow
    $running | Stop-Process -Force
    foreach ($process in $running) { $process.WaitForExit() }
}
Reset-BuildDirectory $pubDir
dotnet publish src\Stagecraft.Cli -c $Config -r $Rid --self-contained `
    -p:PublishSingleFile=false -p:DebugType=embedded `
    -p:PublishReadyToRun=true `
    -o $pubDir --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Host "PUBLISH FAILED - binary at $exe is STALE." -ForegroundColor Red
    exit $LASTEXITCODE
}

dotnet publish src\Stagecraft.Studio -c $Config -r $Rid --self-contained `
    -p:PublishSingleFile=false -p:DebugType=embedded `
    -p:PublishReadyToRun=true `
    -o $pubDir --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Host "STUDIO PUBLISH FAILED - binary at $studioExe is STALE." -ForegroundColor Red
    exit $LASTEXITCODE
}

Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE.txt') -Destination $pubDir -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets/icon/stagecraft.ico') -Destination (Join-Path $pubDir 'app.ico') -Force
$assetsDir = Join-Path $PSScriptRoot 'assets'
if (Test-Path -LiteralPath $assetsDir) { Copy-Item -LiteralPath $assetsDir -Destination $pubDir -Recurse -Force }
$reference = Join-Path $PSScriptRoot 'docs/language-reference.md'
if (Test-Path -LiteralPath $reference) { Copy-Item -LiteralPath $reference -Destination $pubDir -Force }
$syntaxes = Join-Path $PSScriptRoot 'syntaxes'
if (Test-Path -LiteralPath $syntaxes) { Copy-Item -LiteralPath $syntaxes -Destination $pubDir -Recurse -Force }

if (-not (Test-Path $exe)) { throw "stagecraft.exe missing from $pubDir" }
if (-not (Test-Path $studioExe)) { throw "Stagecraft.Studio.exe missing from $pubDir" }
Write-Host "`nDone. Output: $pubDir" -ForegroundColor Green
Write-Host "  version: $(& $exe --version)"
