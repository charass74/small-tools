param([switch]$Test,[string]$SavePath,[string]$GameImage)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath $framework)) {$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'}
$csc=Join-Path $framework 'csc.exe'
$wpf=Join-Path $framework 'WPF'
$flags=@('/nologo','/codepage:65001','/optimize+','/platform:x64','/r:System.Xaml.dll','/r:System.IO.Compression.dll',"/r:$wpf\WindowsBase.dll","/r:$wpf\PresentationFramework.dll","/r:$wpf\PresentationCore.dll")
$source=@('Draft.cs','Editor.cs','Pages.cs','History.cs','SaveStore.cs','SaveFormat.cs','Board.cs','LiveTable.cs','Overlay.cs','GlassStrip.cs','Hand.cs','CardCatalog.cs','DealChannel.cs','ModSetup.cs','DealPage.cs')
& $csc @flags /out:IconMaker.exe IconMaker.cs
if ($LASTEXITCODE -ne 0) {throw 'Icon builder failed.'}
& .\IconMaker.exe
if ($LASTEXITCODE -ne 0) {throw 'Icon creation failed.'}
$flags+=@('/resource:Shell.xaml,Shell.xaml','/resource:ShotTrickDeal.lua,ShotTrickDeal.lua','/win32icon:ShotTrick.ico')
& $csc @flags /target:winexe /out:ShotTrick.exe @source
if ($LASTEXITCODE -ne 0) {throw 'Build failed.'}
if($Test) {
  & $csc @flags /target:exe /main:Tests /out:Tests.exe @source Tests.cs BoardTests.cs HandTests.cs ModSetupTests.cs DealChannelTests.cs
  if ($LASTEXITCODE -ne 0) {throw 'Test build failed.'}
  if($SavePath -and $GameImage){& .\Tests.exe $SavePath $GameImage}
  elseif($SavePath){& .\Tests.exe $SavePath}else{& .\Tests.exe}
  if ($LASTEXITCODE -ne 0) {throw 'Test suite failed.'}
}
Get-FileHash -Algorithm SHA256 -LiteralPath .\ShotTrick.exe

