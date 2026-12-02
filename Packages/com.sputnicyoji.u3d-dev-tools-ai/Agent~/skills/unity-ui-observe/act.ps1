# act + 截图取证：结果 json、Game 视图 png 与帧号旁注用同一个编号，默认不覆盖已有证据。
# 用法：
#   .\act.ps1 -Dir <证据目录> -Label "claim" [-Project <Unity 工程根>] [-Mode ui] --id "Canvas/Claim Btn" --to-id "Canvas/Drop Zone"
#   .\act.ps1 -Dir <证据目录> -Label "claim" -PassArgs @('--id', 'Canvas/Claim Btn')
# 实现在 evidence.py（跨平台）；macOS / Linux 上直接 python3 evidence.py act ...
param(
    [string] $Dir = '',
    [string] $Label = '',
    [string] $Project = '',
    [int] $EditorPid = 0,
    [int] $Seq = 0,
    [switch] $Force,
    [double] $Settle = 2,
    [double] $Timeout = 40,
    [string] $Mode = 'auto',
    [switch] $Snapshot,
    [string] $UiClient = '',
    [string] $DebugClient = '',
    [string[]] $PassArgs = @()
)
$ErrorActionPreference = 'Stop'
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
$forwarded = @()
if ($PassArgs.Count -gt 0) { $forwarded += $PassArgs }
if ($args.Count -gt 0) { $forwarded += $args }
$py += '--'
foreach ($arg in $forwarded) {
    if ($arg -ne '--') { $py += $arg }
}
& python @py
exit $LASTEXITCODE
