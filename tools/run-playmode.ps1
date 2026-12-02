<#
.SYNOPSIS
  Batchmode Unity PlayMode test runner for the U3D-Dev-Tools-AI TestProjects.

.DESCRIPTION
  Launches Unity in -batchmode -runTests -testPlatform PlayMode WITHOUT -nographics
  so GameView fixed-resolution presets and GraphicRaycaster HTTP tests run with real
  screen dimensions. Snapshots and restores ProjectSettings afterwards.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Project,
    [string] $Unity = '',
    [string] $EditorVersion = '',
    [string] $TestFilter = '',
    [int]    $TimeoutSec = 600
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-UnityExecutable {
    param(
        [Parameter(Mandatory = $true)] [string] $ProjectPath,
        [string] $RequestedUnity,
        [string] $RequestedVersion
    )

    if (-not [string]::IsNullOrWhiteSpace($RequestedUnity)) {
        if (Test-Path $RequestedUnity) { return (Resolve-Path $RequestedUnity).Path }
        Write-Error "Unity not found: $RequestedUnity"
        exit 3
    }

    foreach ($envName in @('UNITY_EXE', 'UNITY_EDITOR_PATH')) {
        $value = [Environment]::GetEnvironmentVariable($envName)
        if (-not [string]::IsNullOrWhiteSpace($value)) {
            if (Test-Path $value) { return (Resolve-Path $value).Path }
            Write-Error "$envName points to a missing Unity executable: $value"
            exit 3
        }
    }

    $versionFile = Join-Path $ProjectPath 'ProjectSettings\ProjectVersion.txt'
    $projectVersion = $null
    if (Test-Path $versionFile) {
        $match = Select-String -Path $versionFile -Pattern '^m_EditorVersion:\s*(.+)$' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($match) { $projectVersion = $match.Matches[0].Groups[1].Value.Trim() }
    }
    if (-not [string]::IsNullOrWhiteSpace($RequestedVersion)) { $projectVersion = $RequestedVersion }

    $editorRoots = @(
        'C:\Program Files\Unity\Hub\Editor',
        'C:\Program Files\Unity Hub\Editor'
    )
    if ($projectVersion) {
        foreach ($root in $editorRoots) {
            foreach ($exe in @('Unity.exe', 'Unity.cmd')) {
                $candidate = Join-Path $root "$projectVersion\Editor\$exe"
                if (Test-Path $candidate) { return (Resolve-Path $candidate).Path }
            }
        }
        Write-Error "Unity $projectVersion not found. Pass -Unity or set UNITY_EXE / UNITY_EDITOR_PATH."
        exit 3
    }

    Write-Error "Unity not found. Pass -Unity or set UNITY_EXE / UNITY_EDITOR_PATH."
    exit 3
}

if (Test-Path $Project) {
    $projectPath = (Resolve-Path $Project).Path
} else {
    $projectPath = Join-Path $repoRoot "TestProjects\$Project"
}
if (-not (Test-Path (Join-Path $projectPath 'ProjectSettings\ProjectVersion.txt'))) {
    Write-Error "Not a Unity project: $projectPath"
    exit 3
}
$Unity = Resolve-UnityExecutable -ProjectPath $projectPath -RequestedUnity $Unity -RequestedVersion $EditorVersion

$resultsDir = Join-Path $projectPath 'TestResults'
New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null
$stamp      = Get-Date -Format 'yyyyMMdd-HHmmss'
$resultsXml = Join-Path $resultsDir "playmode-$stamp.xml"
$logFile    = Join-Path $resultsDir "playmode-$stamp.log"

$lock = Join-Path $projectPath 'Temp\UnityLockfile'
if (Test-Path $lock) {
    Write-Host "[run-playmode] removing stale lockfile: $lock"
    Remove-Item $lock -Force -ErrorAction SilentlyContinue
}

$settingsDir = Join-Path $projectPath 'ProjectSettings'
$settingsSnapshot = @{}
Get-ChildItem -Path $settingsDir -File | ForEach-Object {
    $settingsSnapshot[$_.FullName] = [IO.File]::ReadAllBytes($_.FullName)
}
if (-not [string]::IsNullOrWhiteSpace($EditorVersion)) {
    [IO.File]::WriteAllText((Join-Path $settingsDir 'ProjectVersion.txt'),
        "m_EditorVersion: $EditorVersion`n", (New-Object Text.UTF8Encoding $false))
}

function Restore-ProjectSettings {
    $restored = 0
    foreach ($path in $settingsSnapshot.Keys) {
        $original = $settingsSnapshot[$path]
        $current = if (Test-Path $path) { [IO.File]::ReadAllBytes($path) } else { $null }
        if ($null -eq $current -or -not [Linq.Enumerable]::SequenceEqual([byte[]]$current, [byte[]]$original)) {
            [IO.File]::WriteAllBytes($path, $original)
            $restored++
        }
    }
    if ($restored -gt 0) { Write-Host "[run-playmode] restored $restored ProjectSettings file(s)" }
}

Write-Host "[run-playmode] project : $projectPath"
Write-Host "[run-playmode] unity   : $Unity"
Write-Host "[run-playmode] results : $resultsXml"
Write-Host "[run-playmode] log     : $logFile"
Write-Host "[run-playmode] launching Unity batchmode PlayMode (timeout ${TimeoutSec}s)..."

$code = 0
try {
    $code = & {
        $unityArgs = @(
            '-batchmode', '-runTests',
            '-projectPath', $projectPath,
            '-testPlatform', 'PlayMode',
            '-testResults', $resultsXml,
            '-logFile', $logFile
        )
        if (-not [string]::IsNullOrWhiteSpace($TestFilter)) {
            $unityArgs += @('-testFilter', $TestFilter)
        }
        $proc = Start-Process -FilePath $Unity -ArgumentList $unityArgs -PassThru
        $deadline = (Get-Date).AddSeconds($TimeoutSec)
        $shutdownSeenAt = $null
        while (-not $proc.HasExited) {
            if ((Get-Date) -ge $deadline) {
                Write-Host "[run-playmode] TIMEOUT after ${TimeoutSec}s; killing pid $($proc.Id)"
                try { $proc.Kill() } catch {}
                return 4
            }
            if ((Test-Path $resultsXml) -and (Test-Path $logFile)) {
                if ($null -eq $shutdownSeenAt) {
                    $disconnected = Select-String -Path $logFile -Pattern 'LicenseClient.*channel disconnected successfully' -Quiet -ErrorAction SilentlyContinue
                    if ($disconnected) {
                        $shutdownSeenAt = Get-Date
                    }
                } elseif (((Get-Date) - $shutdownSeenAt).TotalSeconds -ge 10) {
                    Write-Host "[run-playmode] Unity hung >10s after LicenseClient disconnect; terminating pid $($proc.Id)"
                    try { $proc.Kill() } catch {}
                    break
                }
            }
            Start-Sleep -Seconds 1
        }
        [void]$proc.WaitForExit()
        $exit = $proc.ExitCode
        Write-Host "[run-playmode] Unity exited with code $exit"

        if (-not (Test-Path $resultsXml)) {
            Write-Host "[run-playmode] NO result XML. Tail of log:"
            if (Test-Path $logFile) { Get-Content $logFile -Tail 40 | ForEach-Object { Write-Host "  $_" } }
            return 3
        }

        [xml]$doc = Get-Content $resultsXml
        $run = $doc.'test-run'
        $total   = [int]$run.total
        $passed  = [int]$run.passed
        $failed  = [int]$run.failed
        $skipped = [int]$run.skipped
        $result  = $run.result
        Write-Host ""
        Write-Host "[run-playmode] ===== RESULT: $result ====="
        Write-Host "[run-playmode] total=$total passed=$passed failed=$failed skipped=$skipped"
        if ($total -eq 0 -or $failed -gt 0 -or $result -ne 'Passed') {
            $doc.SelectNodes("//test-case[@result='Failed']") | ForEach-Object {
                Write-Host "  FAIL: $($_.fullname)"
                $msg = $_.SelectSingleNode('failure/message')
                if ($msg) { Write-Host "        $($msg.InnerText.Trim())" }
            }
            return 2
        }
        Write-Host "[run-playmode] all green"
        return 0
    }
}
finally {
    Restore-ProjectSettings
}
exit $code
