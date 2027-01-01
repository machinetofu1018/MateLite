$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$fx = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$sources = Get-ChildItem -Path $PSScriptRoot -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName }
& "$fx\csc.exe" /nologo /langversion:5 /target:winexe /platform:x64 /main:MateLite.Program /out:..\MateLiteSuite.next.exe /win32icon:Mate.ico /resource:Mate.ico,logo.ico "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\WindowsBase.dll" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll /r:System.Web.Extensions.dll /codepage:65001 /utf8output /optimize+ $sources
if ($LASTEXITCODE) { throw "compile failed" }
Write-Host "Built ..\MateLiteSuite.next.exe successfully."
