param(
    [string]$Version='0.3.28',
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [Parameter(Mandatory=$true)][string]$StageDirectory,
    [Parameter(Mandatory=$true)][string]$InstallerPath
)
$ErrorActionPreference='Stop'
$stage=[IO.Path]::GetFullPath($StageDirectory)
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $stage){throw 'Use a new empty staging path.'}
$zip=Join-Path $output "WarhammerCoop-$Version-experimental-Windows.zip"
if(Test-Path -LiteralPath $zip){throw 'Refusing to replace an existing release ZIP.'}
foreach($file in @('WarhammerCoop.dll','WarhammerCoopBootstrap.dll')){
    $path=Join-Path $PSScriptRoot $file
    if([Reflection.AssemblyName]::GetAssemblyName($path).Version -ne [version]"$Version.0"){throw "Wrong assembly version: $file"}
    $binary=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($path))
    if($binary.Contains('TestRevivalInput')){throw 'Test fixture is present in release DLL.'}
}
foreach($dir in @('BepInEx/plugins','mods/WarhammerCoop','source/src','source/bootstrap','source/tests','source/assets')){
    New-Item -ItemType Directory -Path (Join-Path $stage $dir) -Force | Out-Null
}
New-Item -ItemType Directory -Path $output -Force | Out-Null
Copy-Item -LiteralPath $InstallerPath -Destination (Join-Path $stage 'Install.exe')
foreach($file in @('README.md','THIRD_PARTY_NOTICES.md','.gitignore')){
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stage
}
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $PSScriptRoot 'validation.md') (Join-Path $stage 'VALIDATION.md')
Copy-Item (Join-Path $PSScriptRoot 'WarhammerCoop.dll') (Join-Path $stage 'mods/WarhammerCoop/WarhammerCoop.dll')
Copy-Item (Join-Path $PSScriptRoot 'WarhammerCoopBootstrap.dll') (Join-Path $stage 'BepInEx/plugins/WarhammerCoopBootstrap.dll')
foreach($dir in @('src','bootstrap','tests')){
    Copy-Item (Join-Path $PSScriptRoot "$dir/*.cs") (Join-Path $stage "source/$dir")
}
Copy-Item (Join-Path $PSScriptRoot 'tests/run.ps1') (Join-Path $stage 'source/tests')
foreach($file in @('coop-banner.png','ork-raiders.png')){
    Copy-Item (Join-Path $PSScriptRoot "assets/$file") (Join-Path $stage 'source/assets')
}
foreach($file in @('build.ps1','package.ps1','InstallGui.cs','LICENSE')){
    Copy-Item (Join-Path $PSScriptRoot $file) (Join-Path $stage 'source')
}
$manifest=foreach($file in Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName){
    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLower()+'  '+$file.FullName.Substring($stage.Length+1).Replace('\','/')
}
Set-Content (Join-Path $stage 'SHA256SUMS.txt') $manifest -Encoding utf8
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$archive=[IO.Compression.ZipFile]::OpenRead($zip)
try{
    $reader=[IO.StreamReader]::new($archive.GetEntry('SHA256SUMS.txt').Open())
    try{$lines=$reader.ReadToEnd().Split("`n")}finally{$reader.Dispose()}
    foreach($line in $lines){
        if(!$line.Trim()){continue};$parts=$line.Trim().Split(@('  '),2,[StringSplitOptions]::None)
        $entry=$archive.GetEntry($parts[1]);if(!$entry){throw 'Missing ZIP payload'}
        $stream=$entry.Open();$sha=[Security.Cryptography.SHA256]::Create()
        try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLower()}finally{$stream.Dispose();$sha.Dispose()}
        if($hash -ne $parts[0]){throw "ZIP checksum mismatch: $($parts[1])"}
    }
    "Verified $($archive.Entries.Count) ZIP entries."
}finally{$archive.Dispose()}
$digest=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLower()
Set-Content -LiteralPath "$zip.sha256" -Value "$digest  $([IO.Path]::GetFileName($zip))" -Encoding ascii
Write-Output $zip
