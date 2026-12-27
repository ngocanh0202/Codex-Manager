# Builds artifacts/CodexManager-Setup-<Version>-x64.exe. Needs the .NET SDK, the maui-windows workload and Inno Setup 6.
param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')] [string] $Version = '0.1.0',
    [switch] $SkipTests
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
$artifacts = "$root\artifacts"
$staging = "$artifacts\staging"
$number = $Version.Split('-')[0]

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing: winget install JRSoftware.InnoSetup' }

if (-not $SkipTests) { dotnet test "$root\tests\Cxm.Tests" }

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish "$root\src\Cxm.Desktop" -c Release -f net10.0-windows10.0.19041.0 --self-contained -o "$staging\desktop" `
    "-p:ApplicationDisplayVersion=$number" "-p:InformationalVersion=$Version"
dotnet publish "$root\src\Cxm.Cli" -c Release -r win-x64 --self-contained -o "$staging\cli" "-p:Version=$Version"
Get-ChildItem $staging -Recurse -Filter *.pdb | Remove-Item

# Code signing goes here: sign CodexManager.exe and cxm.exe in $staging now, and the installer after ISCC.

& $iscc /Qp "/DAppVersion=$Version" "/DFileVersion=$number" "/DSource=$staging" "/DOutput=$artifacts" "$PSScriptRoot\CodexManager.iss"
Get-Item "$artifacts\CodexManager-Setup-$Version-x64.exe"
