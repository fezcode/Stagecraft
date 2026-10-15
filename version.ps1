<#
.SYNOPSIS
  Read, set, or bump the Stagecraft release version across all the places it lives,
  then verify those places agree.

.DESCRIPTION
  The version appears in src/Stagecraft.Cli/Stagecraft.Cli.csproj (<Version>,
  <AssemblyVersion>, <FileVersion>), in Directory.Build.props (<Version>, the
  default for every other assembly we ship) and in forge.toml (the [app]
  version, the three "Stagecraft x.y.z" wizard strings, and the registry Version
  data). This script keeps them in lockstep so a release can't ship mismatched
  numbers.

.EXAMPLE
  .\version.ps1                  # report current version + consistency
  .\version.ps1 -Set 0.4.0       # set everywhere, then verify
  .\version.ps1 -Bump patch      # 0.3.11 -> 0.3.12 everywhere, then verify
  .\version.ps1 -Bump minor -DryRun
#>
param(
    [string] $Set,
    [ValidateSet('patch', 'minor', 'major')]
    [string] $Bump,
    [switch] $Get,
    [switch] $DryRun,
    [string] $RepoRoot = $PSScriptRoot
)

# ---- pure version helpers ---------------------------------------------------

function Parse-SemVer([string] $text) {
    if ($text -notmatch '^\s*(\d+)\.(\d+)\.(\d+)\s*$') {
        throw "Not a valid x.y.z version: '$text'"
    }
    [pscustomobject]@{
        Major = [int]$Matches[1]
        Minor = [int]$Matches[2]
        Patch = [int]$Matches[3]
    }
}

function Format-SemVer($v, [switch] $Assembly) {
    if ($Assembly) { "{0}.{1}.{2}.0" -f $v.Major, $v.Minor, $v.Patch }
    else           { "{0}.{1}.{2}"   -f $v.Major, $v.Minor, $v.Patch }
}

function Step-SemVer([string] $current, [string] $kind) {
    $v = Parse-SemVer $current
    switch ($kind) {
        'patch' { $v.Patch++ }
        'minor' { $v.Minor++; $v.Patch = 0 }
        'major' { $v.Major++; $v.Minor = 0; $v.Patch = 0 }
        default { throw "Unknown bump kind: '$kind'" }
    }
    Format-SemVer $v
}

function Normalize-Ver([string] $s) {
    # Collapse a 3- or 4-part version to canonical x.y.z (drops the trailing .0
    # from assembly/file versions).
    $s.Trim() -replace '^(\d+\.\d+\.\d+)\.0$', '$1'
}

# ---- file locations ---------------------------------------------------------

function Get-CsprojPath([string] $root) { Join-Path $root 'src/Stagecraft.Cli/Stagecraft.Cli.csproj' }
function Get-PropsPath ([string] $root) { Join-Path $root 'Directory.Build.props' }
function Get-ForgePath ([string] $root) { Join-Path $root 'forge.toml' }

# Every place a version lives, as { Where = <label>; Value = <canonical x.y.z> }.
function Get-VersionItems([string] $root) {
    $cs = [System.IO.File]::ReadAllText((Get-CsprojPath $root))
    $pr = [System.IO.File]::ReadAllText((Get-PropsPath $root))
    $fg = [System.IO.File]::ReadAllText((Get-ForgePath $root))
    $items = New-Object System.Collections.Generic.List[object]

    if ($cs -match '<Version>\s*(\d+(?:\.\d+)+)\s*</Version>') {
        $items.Add([pscustomobject]@{ Where = 'csproj <Version>'; Value = (Normalize-Ver $Matches[1]) })
    }
    if ($cs -match '<AssemblyVersion>\s*(\d+(?:\.\d+)+)\s*</AssemblyVersion>') {
        $items.Add([pscustomobject]@{ Where = 'csproj <AssemblyVersion>'; Value = (Normalize-Ver $Matches[1]) })
    }
    if ($cs -match '<FileVersion>\s*(\d+(?:\.\d+)+)\s*</FileVersion>') {
        $items.Add([pscustomobject]@{ Where = 'csproj <FileVersion>'; Value = (Normalize-Ver $Matches[1]) })
    }
    if ($pr -match '<Version>\s*(\d+(?:\.\d+)+)\s*</Version>') {
        $items.Add([pscustomobject]@{ Where = 'props <Version>'; Value = (Normalize-Ver $Matches[1]) })
    }
    if ($fg -match '(?m)^version\s*=\s*"(\d+(?:\.\d+)+)"') {
        $items.Add([pscustomobject]@{ Where = 'forge [app] version'; Value = (Normalize-Ver $Matches[1]) })
    }
    $wiz = [regex]::Matches($fg, 'Stagecraft (\d+\.\d+\.\d+)')
    for ($i = 0; $i -lt $wiz.Count; $i++) {
        $items.Add([pscustomobject]@{ Where = "forge wizard string #$($i + 1)"; Value = (Normalize-Ver $wiz[$i].Groups[1].Value) })
    }
    if ($fg -match 'value\s*=\s*"Version"\s*\r?\n\s*data\s*=\s*"(\d+(?:\.\d+)+)"') {
        $items.Add([pscustomobject]@{ Where = 'forge registry Version'; Value = (Normalize-Ver $Matches[1]) })
    }
    if ($items.Count -ne 9 -or $wiz.Count -ne 3) {
        throw "Expected all 9 release version locations (including 3 wizard strings); found $($items.Count). Restore missing version fields before building or releasing."
    }
    , $items.ToArray()
}

# Rewrite every location to $target (csproj assembly/file get the .0 suffix).
# Targeted replacements only — decoys like name = "Stagecraft" or the InstallDir
# registry entry are left alone.
function Set-Versions([string] $root, [string] $target, [switch] $DryRun) {
    $v      = Parse-SemVer $target          # validates the input
    $target = Format-SemVer $v
    $asm    = Format-SemVer $v -Assembly

    $csprojPath = Get-CsprojPath $root
    $propsPath  = Get-PropsPath  $root
    $forgePath  = Get-ForgePath  $root
    $cs = [System.IO.File]::ReadAllText($csprojPath)
    $pr = [System.IO.File]::ReadAllText($propsPath)
    $fg = [System.IO.File]::ReadAllText($forgePath)

    $cs = [regex]::Replace($cs, '(<Version>)\s*\d+(?:\.\d+)+\s*(</Version>)',                 "`${1}$target`${2}")
    $cs = [regex]::Replace($cs, '(<AssemblyVersion>)\s*\d+(?:\.\d+)+\s*(</AssemblyVersion>)', "`${1}$asm`${2}")
    $cs = [regex]::Replace($cs, '(<FileVersion>)\s*\d+(?:\.\d+)+\s*(</FileVersion>)',         "`${1}$asm`${2}")

    $pr = [regex]::Replace($pr, '(<Version>)\s*\d+(?:\.\d+)+\s*(</Version>)',                 "`${1}$target`${2}")

    $fg = [regex]::Replace($fg, '(?m)^(version\s*=\s*")\d+(?:\.\d+)+(")', "`${1}$target`${2}")
    $fg = [regex]::Replace($fg, 'Stagecraft \d+\.\d+\.\d+', "Stagecraft $target")
    $fg = [regex]::Replace($fg, '(value\s*=\s*"Version"\s*\r?\n\s*data\s*=\s*")\d+(?:\.\d+)+(")', "`${1}$target`${2}")

    if (-not $DryRun) {
        $enc = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($csprojPath, $cs, $enc)
        [System.IO.File]::WriteAllText($propsPath,  $pr, $enc)
        [System.IO.File]::WriteAllText($forgePath,  $fg, $enc)
    }
}

# Compare every location against $target (defaults to csproj <Version>).
function Test-Consistent([string] $root, [string] $target) {
    $items = Get-VersionItems $root
    if (-not $target) {
        $target = ($items | Where-Object { $_.Where -eq 'csproj <Version>' } | Select-Object -First 1).Value
    }
    $results = foreach ($it in $items) {
        [pscustomobject]@{ Where = $it.Where; Value = $it.Value; Ok = ($it.Value -eq $target) }
    }
    [pscustomobject]@{
        Target = $target
        Items  = $results
        AllOk  = (@($results | Where-Object { -not $_.Ok }).Count -eq 0)
    }
}

# ---- CLI --------------------------------------------------------------------

function Show-Report([string] $root, [string] $target) {
    $c = Test-Consistent $root $target
    Write-Host "Version locations (target $($c.Target)):"
    foreach ($it in $c.Items) {
        $tag   = if ($it.Ok) { 'ok ' } else { 'BAD' }
        $color = if ($it.Ok) { 'DarkGreen' } else { 'Red' }
        Write-Host ("  [{0}] {1,-26} {2}" -f $tag, $it.Where, $it.Value) -ForegroundColor $color
    }
    if ($c.AllOk) { Write-Host "All locations agree." -ForegroundColor Green }
    else          { Write-Host "MISMATCH: not all locations agree." -ForegroundColor Red }
    $c.AllOk
}

function Main {
    if ($Set -and $Bump) { Write-Error 'Specify only one of -Set or -Bump.'; exit 2 }

    if ($Set) {
        $target = Format-SemVer (Parse-SemVer $Set)
    }
    elseif ($Bump) {
        $cur = ((Get-VersionItems $RepoRoot) | Where-Object { $_.Where -eq 'csproj <Version>' } | Select-Object -First 1).Value
        if (-not $cur) { Write-Error 'Could not read current version from csproj.'; exit 2 }
        $target = Step-SemVer $cur $Bump
        Write-Host "Bumping $cur -> $target ($Bump)" -ForegroundColor Cyan
    }
    else {
        # Report-only mode.
        $ok = Show-Report $RepoRoot $null
        exit ([int](-not $ok))
    }

    if ($DryRun) {
        Write-Host "DryRun: would set version to $target everywhere (no files written)." -ForegroundColor Yellow
        exit 0
    }

    Set-Versions $RepoRoot $target
    Write-Host "Set version to $target. Verifying..." -ForegroundColor Cyan
    $ok = Show-Report $RepoRoot $target
    exit ([int](-not $ok))
}

# Run Main only when executed directly; dot-sourcing (e.g. from tests) sets
# InvocationName to '.' and must not trigger the CLI.
if ($MyInvocation.InvocationName -ne '.') { Main }
