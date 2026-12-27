# Installs the built installer, opens the app and cxm, then uninstalls. Uses temporary folders for all data.
param([Parameter(Mandatory)] [string] $Installer)
$ErrorActionPreference = 'Stop'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B0E5C0B-4C0F-4B7E-9B63-2D8B0B8F5E11}_is1'
if (Test-Path $key) { throw 'Codex Manager is already installed for this user; not touching it.' }

$work = Join-Path ([IO.Path]::GetTempPath()) "cxm-install-$PID"
$app = "$work\Codex Manager"
$env:CXM_HOME = "$work\cxm"; $env:CODEX_HOME = "$work\codex"
$pathBefore = (Get-Item HKCU:\Environment).GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
$pathKind = if ($null -ne $pathBefore) { (Get-Item HKCU:\Environment).GetValueKind('Path') }
function Assert($condition, $message) { if (-not $condition) { throw "FAILED: $message" }; "ok: $message" }

$setup = Start-Process $Installer '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=addpath', "/DIR=`"$app`"", "/LOG=`"$work.log`"" -PassThru -Wait
try {
    Assert ($setup.ExitCode -eq 0) 'installs without administrator rights'
    Assert ((Get-Item HKCU:\Environment).GetValue('Path', '', 'DoNotExpandEnvironmentNames').EndsWith("$app\cli")) 'cxm is on the PATH'
    & "$app\cli\cxm.exe" help | Out-Null
    Assert ($LASTEXITCODE -eq 0) 'cxm starts'

    $process = Start-Process "$app\CodexManager.exe" -PassThru
    $deadline = (Get-Date).AddSeconds(40)
    while (-not $process.HasExited -and $process.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300; $process.Refresh() }
    Start-Sleep 4
    Assert (-not $process.HasExited -and $process.MainWindowHandle -ne 0) 'the app opens a window and stays open'
    Assert (Test-Path "$env:LOCALAPPDATA\CodexManager\WebView2") 'browser data is outside the program folder'
    $process.CloseMainWindow() | Out-Null
    Assert ($process.WaitForExit(15000)) 'the app closes'
}
finally {
    if ($process -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
    Start-Sleep 2 # WebView2 processes finish a moment later
    if (Test-Path "$app\unins000.exe") { Start-Process "$app\unins000.exe" '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait }
}
foreach ($i in 1..20) { if (-not (Test-Path $app)) { break }; Start-Sleep -Milliseconds 500 }
Assert (-not (Test-Path $app)) 'uninstalling removes the program folder'
Assert (-not (Test-Path $key)) 'uninstalling removes the entry in Windows settings'
$after = (Get-Item HKCU:\Environment).GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
Assert ("$after" -eq "$pathBefore".Trim(';')) 'the PATH is as before'
Remove-Item $work, "$work.log" -Recurse -Force -ErrorAction SilentlyContinue
