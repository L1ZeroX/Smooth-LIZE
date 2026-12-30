param([switch]$TestModern)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
[void][IO.Directory]::CreateDirectory("$PSScriptRoot\..\dist")
$refs=@("System.dll","System.Core.dll","System.Xaml.dll","System.Drawing.dll","System.Windows.Forms.dll","Microsoft.CSharp.dll","$fx\WPF\WindowsBase.dll","$fx\WPF\PresentationCore.dll","$fx\WPF\PresentationFramework.dll","$fx\WPF\UIAutomationTypes.dll","$fx\WPF\UIAutomationClient.dll") |ForEach-Object {"/r:$_"}
$metadata=Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata\10.*\Windows.winmd" -File | Sort-Object FullName -Descending | Select-Object -First 1
if(!$metadata){throw 'Windows 10 SDK metadata required'}
$refs+=@("/r:$($metadata.FullName)","/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$fx\System.Numerics.dll","/r:$fx\System.Numerics.Vectors.dll","/r:$fx\System.Runtime.dll")
$refs+="/r:$fx\Accessibility.dll"
try {
 if($TestModern){
  & "$fx\csc.exe" /nologo /platform:x64 /target:exe /optimize+ /codepage:65001 /define:TEST /main:LizeDesk.ModernTests /out:..\dist\MenuTests.exe @refs Host.cs View.cs Look.cs HoverHost.cs DeskHover.cs ShellArt.cs CardGlass.cs MenuGlass.cs MenuCurtain.cs WindowScope.cs ModernMenu.cs DirectMenu.cs ModernTests.cs
  if($LASTEXITCODE){throw "Test build failed"}
  & ..\dist\MenuTests.exe
  if($LASTEXITCODE){throw "Menu tests failed"}
  return
 }
 & "$fx\csc.exe" /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 /out:..\dist\SmoothMenu.exe @refs Host.cs View.cs Look.cs HoverHost.cs DeskHover.cs ShellArt.cs CardGlass.cs MenuGlass.cs MenuCurtain.cs WindowScope.cs ModernMenu.cs DirectMenu.cs
 if($LASTEXITCODE){throw "SmoothMenu failed"}
} finally {Pop-Location}