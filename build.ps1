param(
    [Parameter(Mandatory=$true)][string]$GamePath,
    [string]$DotnetRoot = (Split-Path (Get-Command dotnet -ErrorAction Stop).Source),
    [string]$BuildDirectory = (Join-Path $PSScriptRoot 'build')
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$sdk = Get-ChildItem -LiteralPath (Join-Path $DotnetRoot 'sdk') -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'A .NET SDK is required.' }
$compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$runtime = Join-Path $game 'dotnet'
$interop = Join-Path $game 'BepInEx\interop'
$core = Join-Path $game 'BepInEx\core'
foreach($folder in @($runtime,$interop,$core)) {
    if (!(Test-Path -LiteralPath $folder)) { throw "Missing folder: $folder. Start BepInEx once to generate interop assemblies." }
}
$build = $BuildDirectory
New-Item -ItemType Directory -Path $build -Force | Out-Null
$lines = @('/nostdlib+','/target:library','/nullable:enable','/langversion:latest',('/out:"'+(Join-Path $PSScriptRoot 'WarhammerCoop.dll')+'"'))
$lines += Get-ChildItem -LiteralPath $runtime -Filter '*.dll' | Where-Object {
    $_.Name -match '^(System\.|Microsoft\.CSharp|netstandard|mscorlib)' -and $_.Name -notmatch '\.Native\.dll'
} | ForEach-Object { '/reference:"'+$_.FullName+'"' }
$lines += Get-ChildItem -LiteralPath $interop -Filter '*.dll' | ForEach-Object {
    $prefix = if($_.Name -eq 'VampireSurvivors.Runtime.dll') { '/reference:Game=' } else { '/reference:' }
    $prefix+'"'+$_.FullName+'"'
}
foreach($name in @('BepInEx.Core.dll','BepInEx.Unity.IL2CPP.dll','Il2CppInterop.Runtime.dll','0Harmony.dll')) {
    $lines += '/reference:"'+(Join-Path $core $name)+'"'
}
$lines += Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object { '"'+$_.FullName+'"' }
$lines += '/resource:"'+(Join-Path $PSScriptRoot 'assets\coop-banner.png')+'",WarhammerCoop.coop-banner.png'
$lines += '/resource:"'+(Join-Path $PSScriptRoot 'assets\ork-raiders.png')+'",WarhammerCoop.ork-raiders.png'
$rsp = Join-Path $build 'compiler.rsp'
Set-Content -LiteralPath $rsp -Value $lines -Encoding utf8
& (Join-Path $DotnetRoot 'dotnet.exe') $compiler /noconfig ('@'+$rsp)
if($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
$bootstrapLines = $lines | Where-Object { $_ -notmatch '^/out:|^/resource:|\\src\\' }
$bootstrapLines += '/out:"'+(Join-Path $PSScriptRoot 'WarhammerCoopBootstrap.dll')+'"'
$bootstrapLines += '"'+(Join-Path $PSScriptRoot 'bootstrap\Bootstrap.cs')+'"'
$bootstrapRsp=Join-Path $build 'bootstrap.rsp'
Set-Content -LiteralPath $bootstrapRsp -Value $bootstrapLines -Encoding utf8
& (Join-Path $DotnetRoot 'dotnet.exe') $compiler /noconfig ('@'+$bootstrapRsp)
if($LASTEXITCODE -ne 0) { throw 'Bootstrap compilation failed.' }
Write-Output (Join-Path $PSScriptRoot 'WarhammerCoop.dll')
