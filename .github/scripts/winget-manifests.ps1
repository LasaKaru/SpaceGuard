# Writes winget manifests (schema 1.6) for a SpaceGuard release.
# Two packages: HelaO2.SpaceGuard (the app, portable zip) and HelaO2.SpaceGuard.CLI (the `spaceguard` command).
# The release workflow attaches the result; submit it to microsoft/winget-pkgs as described in docs/winget.md.
param(
    [Parameter(Mandatory)][string]$Version,      # e.g. 1.1.0
    [Parameter(Mandatory)][string]$AppZip,       # local path of SpaceGuard-<v>-win-x64.zip
    [Parameter(Mandatory)][string]$CliZip,       # local path of spaceguard-cli-<v>-win-x64.zip
    [string]$Repository = "LasaKaru/SpaceGuard",
    [string]$Out = "dist/winget",
    [string]$ReleaseDate = (Get-Date -Format "yyyy-MM-dd")
)
$ErrorActionPreference = "Stop"
$schema = "1.6.0"
$tag = "v$Version"
$base = "https://github.com/$Repository/releases/download/$tag"

function Write-Manifest([string]$dir, [string]$name, [string]$type, [string]$body) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    $header = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$type.$schema.schema.json`n"
    $text = $header + $body.Trim() + "`nManifestType: $type`nManifestVersion: $schema`n"
    # winget-pkgs wants UTF-8 without BOM and LF line endings.
    [IO.File]::WriteAllText((Join-Path $dir $name), ($text -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
}

function Write-Package([string]$id, [string]$zip, [string]$exe, [string]$alias, [string]$packageName, [string]$short, [string]$description, [string[]]$tags) {
    $sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToUpper()
    $url = "$base/$([IO.Path]::GetFileName($zip))"
    $dir = Join-Path $Out (Join-Path ($id -replace '\.', '/') $Version)
    $tagLines = ($tags | ForEach-Object { "- $_" }) -join "`n"
    $descLines = ($description -split "`n" | ForEach-Object { "  $_" }) -join "`n"

    Write-Manifest $dir "$id.yaml" "version" @"
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
"@

    Write-Manifest $dir "$id.installer.yaml" "installer" @"
PackageIdentifier: $id
PackageVersion: $Version
MinimumOSVersion: 10.0.17763.0
InstallerType: zip
NestedInstallerType: portable
NestedInstallerFiles:
- RelativeFilePath: $exe
  PortableCommandAlias: $alias
ReleaseDate: $ReleaseDate
Installers:
- Architecture: x64
  InstallerUrl: $url
  InstallerSha256: $sha
"@

    Write-Manifest $dir "$id.locale.en-US.yaml" "defaultLocale" @"
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: HelaO2
PublisherUrl: https://helao2.com/
PackageName: $packageName
PackageUrl: https://github.com/$Repository
License: Proprietary
Copyright: Copyright (c) HelaO2
ShortDescription: $short
Description: |-
$descLines
Moniker: $alias
Tags:
$tagLines
ReleaseNotesUrl: https://github.com/$Repository/releases/tag/$tag
"@
    Write-Host "Wrote $dir ($sha)"
}

$common = "disk-cleaner", "cleanup", "storage", "duplicates", "registry"

Write-Package "HelaO2.SpaceGuard" $AppZip "SpaceGuard.exe" "spaceguard-app" "SpaceGuard" `
    "Safe, smart disk cleaner for Windows." `
    ("Cleans junk files, invalid registry entries, large and duplicate files, and browser traces.`n" +
     "Nothing is removed until you have reviewed it, and developer folders are protected automatically.") `
    ($common + "privacy")

Write-Package "HelaO2.SpaceGuard.CLI" $CliZip "spaceguard.exe" "spaceguard" "SpaceGuard CLI" `
    "Command-line scans and safe cleaning from SpaceGuard." `
    ("Scan drives, list large files and duplicates, and run safe cleanups from a terminal or script.`n" +
     "Uses the same protection rules as the SpaceGuard app.") `
    ($common + "cli")
