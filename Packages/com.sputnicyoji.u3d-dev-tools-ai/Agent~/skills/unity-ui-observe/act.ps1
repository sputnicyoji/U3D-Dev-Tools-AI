# act + 截图取证：结果 json、Game 视图 png 与帧号旁注用同一个编号，默认不覆盖。
# 用法：
#   .\act.ps1 -Dir <证据目录> -Label "claim" [-Project <Unity 工程根>] [-Mode ui] -- --id "Canvas/Claim Btn" --to-id "Canvas/Drop Zone"
#   .\act.ps1 -Dir <证据目录> -Label "claim" -PassArgs @('--id', 'Canvas/Claim Btn')
# 实现在 evidence.py（跨平台）；macOS / Linux 上直接 python3 evidence.py act ...
$ErrorActionPreference = 'Stop'

$Dir = ''
$Label = ''
$Project = ''
$EditorPid = 0
$Seq = 0
$Force = $false
$Settle = 2.0
$Timeout = 40.0
$Mode = 'auto'
$Snapshot = $false
$UiClient = ''
$DebugClient = ''
$PassArgs = @()
$forwarded = @()

function Parse-BoolArg {
    param([string] $Raw, [string] $FlagName)
    if ($Raw -match '^(?i:true|\$true|1|yes)$') { return $true }
    if ($Raw -match '^(?i:false|\$false|0|no)$') { return $false }
    throw "invalid boolean value '$Raw' for $FlagName"
}

$i = 0
$inPassthrough = $false
while ($i -lt $args.Count) {
    $tokObj = $args[$i]
    $tok = [string]$tokObj
    if ($inPassthrough) {
        $forwarded += $tok
        $i++
        continue
    }
    if ($tok -eq '--') {
        $inPassthrough = $true
        $i++
        continue
    }
    if ($tok.StartsWith('--')) {
        $inPassthrough = $true
        $forwarded += $tok
        $i++
        continue
    }

    $name = $tok
    $inlineVal = $null
    $hasInline = $false
    $colonIdx = $tok.IndexOf(':')
    if ($tok.StartsWith('-') -and $colonIdx -gt 1) {
        $name = $tok.Substring(0, $colonIdx)
        $inlineVal = $tok.Substring($colonIdx + 1)
        $hasInline = $true
    }

    switch ($name.ToLowerInvariant()) {
        '-dir' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Dir requires a value' }; $inlineVal = [string]$args[$i] }
            $Dir = $inlineVal
        }
        '-label' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Label requires a value' }; $inlineVal = [string]$args[$i] }
            $Label = $inlineVal
        }
        '-project' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Project requires a value' }; $inlineVal = [string]$args[$i] }
            $Project = $inlineVal
        }
        '-editorpid' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-EditorPid requires a value' }; $inlineVal = [string]$args[$i] }
            $EditorPid = [int]$inlineVal
        }
        '-seq' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Seq requires a value' }; $inlineVal = [string]$args[$i] }
            $Seq = [int]$inlineVal
        }
        '-settle' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Settle requires a value' }; $inlineVal = [string]$args[$i] }
            $Settle = [double]$inlineVal
        }
        '-timeout' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Timeout requires a value' }; $inlineVal = [string]$args[$i] }
            $Timeout = [double]$inlineVal
        }
        '-mode' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-Mode requires a value' }; $inlineVal = [string]$args[$i] }
            $Mode = $inlineVal
        }
        '-uiclient' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-UiClient requires a value' }; $inlineVal = [string]$args[$i] }
            $UiClient = $inlineVal
        }
        '-debugclient' {
            if (-not $hasInline) { $i++; if ($i -ge $args.Count) { throw '-DebugClient requires a value' }; $inlineVal = [string]$args[$i] }
            $DebugClient = $inlineVal
        }
        '-force' {
            $Force = if ($hasInline) { Parse-BoolArg $inlineVal '-Force' } else { $true }
        }
        '-snapshot' {
            $Snapshot = if ($hasInline) { Parse-BoolArg $inlineVal '-Snapshot' } else { $true }
        }
        '-passargs' {
            if ($hasInline) {
                $PassArgs += $inlineVal
            } else {
                $i++
                if ($i -ge $args.Count) { throw '-PassArgs requires a value' }
                $val = $args[$i]
                if ($val -is [System.Array]) {
                    foreach ($item in $val) { $PassArgs += [string]$item }
                } else {
                    $PassArgs += [string]$val
                }
            }
        }
        default {
            if ($tok.StartsWith('-')) {
                throw "unknown act.ps1 option '$tok'; place target flags after '--' or use -PassArgs @(...)"
            }
            $forwarded += $tok
        }
    }
    $i++
}

if ([string]::IsNullOrWhiteSpace($Dir)) { throw '-Dir is required' }
if ([string]::IsNullOrWhiteSpace($Label)) { throw '-Label is required' }
if ($Mode -notin @('auto', 'ui', 'world')) { throw "-Mode must be 'auto', 'ui', or 'world'" }

$py = @((Join-Path $PSScriptRoot 'evidence.py'), 'act', '--dir', $Dir, '--label', $Label,
        '--settle', $Settle, '--timeout', $Timeout, '--mode', $Mode)
if (-not [string]::IsNullOrWhiteSpace($Project)) { $py += @('--project', $Project) }
if ($EditorPid -gt 0) { $py += @('--pid', $EditorPid) }
if ($Seq -gt 0) { $py += @('--seq', $Seq) }
if ($Force) { $py += '--force' }
if ($Snapshot) { $py += '--snapshot' }
if (-not [string]::IsNullOrWhiteSpace($UiClient)) { $py += @('--ui-client', $UiClient) }
if (-not [string]::IsNullOrWhiteSpace($DebugClient)) { $py += @('--debug-client', $DebugClient) }
$py += '--'
foreach ($arg in ($PassArgs + $forwarded)) {
    if ($arg -ne '--') { $py += $arg }
}
& python @py
exit $LASTEXITCODE
