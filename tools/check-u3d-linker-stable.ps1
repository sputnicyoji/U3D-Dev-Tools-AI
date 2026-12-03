param(
  [string]$RepoRoot = (Resolve-Path ".").Path,
  [switch]$RequireRemoteTags
)

$ErrorActionPreference = "Stop"

function Read-Json($path) {
  Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
}

$packageName = "com.sputnicyoji.u3d-dev-tools-ai"
$packagePath = "Packages/com.sputnicyoji.u3d-dev-tools-ai"
$entryId = "u3d-dev-tools-ai"

$stablePath = Join-Path $RepoRoot "Registry/stable.json"
$snapshotPath = Join-Path $RepoRoot "$packagePath/Registry/stable.json"
$stable = Read-Json $stablePath
$snapshot = Read-Json $snapshotPath

$stableText = (Get-Content -LiteralPath $stablePath -Raw).Replace("`r`n", "`n").TrimEnd("`n")
$snapshotText = (Get-Content -LiteralPath $snapshotPath -Raw).Replace("`r`n", "`n").TrimEnd("`n")
if ($stableText -ne $snapshotText) {
  throw "stable registry snapshot differs from root Registry/stable.json"
}

$entries = @($stable.entries)
if ($entries.Count -ne 1) {
  throw "stable registry must contain exactly one package entry"
}

$entry = $entries[0]
if ($entry.id -ne $entryId) { throw "unexpected stable entry id: $($entry.id)" }
if ($entry.status -ne "ready") { throw "stable registry entry must be ready" }
if ($entry.packageName -ne $packageName) { throw "unexpected packageName: $($entry.packageName)" }
if ($entry.packagePath -ne $packagePath) { throw "unexpected packagePath: $($entry.packagePath)" }

$pkgPath = Join-Path $RepoRoot "$packagePath/package.json"
if (!(Test-Path -LiteralPath $pkgPath)) {
  throw "missing package.json: $pkgPath"
}

$pkg = Read-Json $pkgPath
$expectedRevision = "$entryId-v$($pkg.version)"
if ($entry.revision -ne $expectedRevision) {
  throw "revision mismatch: registry=$($entry.revision) expected=$expectedRevision"
}

function Assert-LocalTag($tag) {
  $tagExists = git -C $RepoRoot tag --list $tag
  if ([string]::IsNullOrWhiteSpace($tagExists)) {
    throw "missing local tag $tag"
  }
}

function Assert-RemoteTag($tag) {
  if (!$RequireRemoteTags) { return }
  $remoteTag = git -C $RepoRoot ls-remote --tags origin $tag
  if ([string]::IsNullOrWhiteSpace($remoteTag)) {
    throw "missing remote origin tag $tag"
  }
}

Assert-LocalTag $entry.revision
Assert-RemoteTag $entry.revision

$devPath = Join-Path $RepoRoot "Registry/dev.json"
$devSnapshotPath = Join-Path $RepoRoot "$packagePath/Registry/dev.json"
$dev = Read-Json $devPath
$devSnapshot = Read-Json $devSnapshotPath

$devText = (Get-Content -LiteralPath $devPath -Raw).Replace("`r`n", "`n").TrimEnd("`n")
$devSnapshotText = (Get-Content -LiteralPath $devSnapshotPath -Raw).Replace("`r`n", "`n").TrimEnd("`n")
if ($devText -ne $devSnapshotText) {
  throw "dev registry snapshot differs from root Registry/dev.json"
}

$devEntries = @($dev.entries)
if ($devEntries.Count -ne 1) {
  throw "dev registry must contain exactly one package entry"
}

$devEntry = $devEntries[0]
if ($devEntry.id -ne $entryId) { throw "unexpected dev entry id: $($devEntry.id)" }
if ($devEntry.status -ne "ready") { throw "dev registry entry must be ready" }
if ($devEntry.packageName -ne $packageName) { throw "unexpected dev packageName: $($devEntry.packageName)" }
if ($devEntry.packagePath -ne $packagePath) { throw "unexpected dev packagePath: $($devEntry.packagePath)" }

if ($devEntry.revision -notmatch '^[0-9a-f]{40}$') {
  throw "dev registry revision must be a 40-hex commit SHA: $($devEntry.revision)"
}
git -C $RepoRoot cat-file -e "$($devEntry.revision)^{commit}" 2>$null
if ($LASTEXITCODE -ne 0) {
  throw "dev registry commit not found in git object database: $($devEntry.revision)"
}

$readmePath = Join-Path $RepoRoot "README.md"
if (!(Test-Path -LiteralPath $readmePath)) {
  throw "missing README.md: $readmePath"
}
$readmeText = Get-Content -LiteralPath $readmePath -Raw
if (!$readmeText.Contains("#$expectedRevision")) {
  throw "README.md does not reference #$expectedRevision"
}

$changelogPath = Join-Path $RepoRoot "changelog.md"
if (!(Test-Path -LiteralPath $changelogPath)) {
  throw "missing changelog.md: $changelogPath"
}
$changelogText = Get-Content -LiteralPath $changelogPath -Raw
$expectedChangelogHeader = "## [$($pkg.version)]"
if (!$changelogText.Contains($expectedChangelogHeader)) {
  throw "changelog.md does not contain $expectedChangelogHeader"
}

Write-Host "stable and dev release checks passed"
