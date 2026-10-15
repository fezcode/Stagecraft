<#
.SYNOPSIS
  Self-test for version.ps1: semver helpers and set/verify on a scratch copy of the versioned files.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'version.ps1')

function Assert-Equal($expected, $actual, [string] $what) {
    if ($expected -ne $actual) { Write-Host "FAIL: $what (expected '$expected', got '$actual')" -ForegroundColor Red; exit 1 }
}

Assert-Equal '0.1.10' (Step-SemVer '0.1.9' 'patch') 'patch bump'
Assert-Equal '0.2.0'  (Step-SemVer '0.1.9' 'minor') 'minor bump'
Assert-Equal '1.0.0'  (Step-SemVer '0.1.9' 'major') 'major bump'
$threw = $false
try { Parse-SemVer 'x' | Out-Null } catch { $threw = $true }
Assert-Equal $true $threw 'Parse-SemVer rejects garbage'

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("stagecraft-version-test-" + [guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path (Join-Path $tmp 'src/Stagecraft.Cli') -Force | Out-Null
    Copy-Item (Join-Path $root 'src/Stagecraft.Cli/Stagecraft.Cli.csproj') (Join-Path $tmp 'src/Stagecraft.Cli/')
    Copy-Item (Join-Path $root 'Directory.Build.props') $tmp
    Copy-Item (Join-Path $root 'forge.toml') $tmp
    Set-Versions $tmp '1.2.3'
    Assert-Equal $true (Test-Consistent $tmp '1.2.3').AllOk 'all locations set to 1.2.3'
    Assert-Equal $true (Test-Consistent $root $null).AllOk 'repository versions agree'
} finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'version.ps1 self-test passed.' -ForegroundColor Green
