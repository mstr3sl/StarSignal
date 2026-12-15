$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /out:StarSignal.exe /reference:System.Web.Extensions.dll Dashboard.cs DiscordRpc.cs PresenceSettings.cs
if ($LASTEXITCODE) { throw 'Dashboard build failed' }
& $csc /nologo /target:winexe /optimize+ /out:StarSignalSetup.exe /resource:StarSignal.exe,StarSignal.exe /reference:Microsoft.CSharp.dll Setup.cs
if ($LASTEXITCODE) { throw 'Installer build failed' }
