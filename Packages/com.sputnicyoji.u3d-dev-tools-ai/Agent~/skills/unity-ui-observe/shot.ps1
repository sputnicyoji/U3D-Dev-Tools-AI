# 只截 Game 视图：png 与帧号旁注（<NNN>-<label>.frame.json）用下一个空编号，默认不覆盖。
# 用法：.\shot.ps1 -Dir <证据目录> -Label "panel open" [-Project <Unity 工程根>] [-Snapshot] [-EditorPid N] [-Seq N] [-Force]
param(
    [Parameter(Mandatory = $true)] [string] $Dir,
    [Parameter(Mandatory = $true)] [string] $Label,
    [string] $Project = '',
    [int] $EditorPid = 0,
    [int] $Seq = 0,
    [switch] $Force,
    [double] $Timeout = 40,
    [switch] $Snapshot,
    [string] $UiClient = '',
    [string] $DebugClient = ''
)
$ErrorActionPreference = 'Stop'
$py = @((Join-Path $PSScriptRoot 'evidence.py'), 'shot', '--dir', $Dir, '--label', $Label,
        '--timeout', $Timeout)
if (-not [string]::IsNullOrWhiteSpace($Project)) { $py += @('--project', $Project) }
if ($EditorPid -gt 0) { $py += @('--pid', $EditorPid) }
if ($Seq -gt 0) { $py += @('--seq', $Seq) }
if ($Force) { $py += '--force' }
if ($Snapshot) { $py += '--snapshot' }
if (-not [string]::IsNullOrWhiteSpace($UiClient)) { $py += @('--ui-client', $UiClient) }
if (-not [string]::IsNullOrWhiteSpace($DebugClient)) { $py += @('--debug-client', $DebugClient) }
& python @py
exit $LASTEXITCODE
