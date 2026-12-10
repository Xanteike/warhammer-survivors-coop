param(
    [Parameter(Mandatory=$true)][string]$DotnetRoot,
    [Parameter(Mandatory=$true)][string]$BuildDirectory
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$build=[IO.Path]::GetFullPath($BuildDirectory)
New-Item -ItemType Directory -Path $build -Force | Out-Null
$sdk=Get-ChildItem (Join-Path $DotnetRoot 'sdk') -Directory | Where-Object Name -match '^8\.0\.\d+$' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
$pack=Get-ChildItem (Join-Path $DotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory | Where-Object Name -match '^8\.0\.\d+$' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
if(!$sdk -or !$pack){throw '.NET SDK 8 and reference pack 8 are required.'}
$binary=Join-Path $build 'network-tests.dll'
$lines=@('/nostdlib+','/target:exe','/nullable:enable','/langversion:latest',('/out:"'+$binary+'"'))
$lines+=Get-ChildItem (Join-Path $pack.FullName 'ref/net8.0') -Filter '*.dll' | ForEach-Object {'/reference:"'+$_.FullName+'"'}
foreach($name in @('Protocol','LanLobby','CampaignTransfer','CombatChannel','CombatWire','HudWire','ChoiceWire','PacketCompression','RealtimeWire','WorldSnapshot','MapRepeats')){
    $lines+='"'+(Join-Path $root "src/$name.cs")+'"'
}
$lines+='"'+(Join-Path $PSScriptRoot 'NetworkTests.cs')+'"'
$rsp=Join-Path $build 'tests.rsp';Set-Content $rsp $lines -Encoding utf8
$dotnet=Join-Path $DotnetRoot 'dotnet.exe'
& $dotnet (Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll') /noconfig "@$rsp"
if($LASTEXITCODE -ne 0){throw 'Test compilation failed.'}
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' | Set-Content (Join-Path $build 'network-tests.runtimeconfig.json') -Encoding utf8
Push-Location $build
try{& $dotnet $binary;if($LASTEXITCODE -ne 0){throw 'Network tests failed.'}}finally{Pop-Location}
