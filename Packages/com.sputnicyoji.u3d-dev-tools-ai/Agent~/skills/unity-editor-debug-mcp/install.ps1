# Sync this skill to ~/.agents/skills/unity-editor-debug-mcp/ and ~/.claude/skills/unity-editor-debug-mcp/.
param(
    [string] $HomeDir = $env:USERPROFILE
)
$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($HomeDir)) { $HomeDir = $HOME }

$srcDir = $PSScriptRoot
Write-Host "src: $srcDir"

foreach ($rootRel in @(".agents\skills", ".claude\skills")) {
    $dstDir = Join-Path $HomeDir (Join-Path $rootRel "unity-editor-debug-mcp")
    Write-Host "dst: $dstDir"
    if (Test-Path $dstDir) { Remove-Item -Recurse -Force $dstDir }
    $refDst = Join-Path $dstDir "references"
    New-Item -ItemType Directory -Path $refDst | Out-Null
    foreach ($name in @("SKILL.md", "client.py", "port_resolver.py")) {
        Copy-Item -Path (Join-Path $srcDir $name) -Destination $dstDir
    }
    $refSrc = Join-Path $srcDir "references"
    if (Test-Path $refSrc) {
        Get-ChildItem -Path $refSrc -File | Where-Object { $_.Extension -notin @(".meta", ".pyc") } | ForEach-Object {
            Copy-Item $_.FullName -Destination $refDst
        }
    }
}
Write-Host "done."
