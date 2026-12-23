param([string]$Feed='',[string]$Destination='')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$app='FufuLauncher/FufuLauncher.csproj'
$tests='FufuLauncher.Tests/FufuLauncher.Tests.csproj'
$restore=@()
if($Feed){$restore=@('--source',$Feed,'-p:NuGetAudit=false')}
if(!$Destination){$Destination=Join-Path $PSScriptRoot 'artifacts/desktop'}
$opts=@('-p:Platform=x64','-p:SelfContained=false','-r','win-x64','-p:Configuration=Release')
dotnet restore $app @restore @opts
if($LASTEXITCODE){throw 'App restore failed'}
dotnet build $app --no-restore -c Release @opts -v:q
if($LASTEXITCODE){throw 'Build failed'}
dotnet publish $app --no-restore --no-build -c Release @opts -o $Destination
if($LASTEXITCODE){throw 'Publish failed'}
$bin='FufuLauncher/bin/x64/Release/net8.0-windows10.0.26100.0/win-x64'
foreach($item in @('Assets','Controls','Strings','Styles','Tray','Views','MainWindow.xbf','App.xbf')){Copy-Item -LiteralPath (Join-Path $bin $item) -Destination $Destination -Recurse -Force}
Copy-Item 'LICENSE' -Destination (Join-Path $Destination 'LICENSE.txt') -Force
foreach($item in @('FufuLauncher.exe','FufuLauncher.dll','FufuLauncher.pri','App.xbf','MainWindow.xbf','LocalFiles/CN-UserAgreement.txt','LocalFiles/EN-UserAgreement.txt','LocalFiles/Help/docs.json')){
 if(!(Test-Path -LiteralPath (Join-Path $Destination $item) -PathType Leaf)){throw "Missing $item"}
}
Write-Host "Desktop ready in $Destination"
