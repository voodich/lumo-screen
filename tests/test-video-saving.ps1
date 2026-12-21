param([string]$Ffmpeg)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(-not $Ffmpeg){$Ffmpeg=Join-Path $root 'Lumo\ffmpeg.exe'}
$Ffmpeg=(Resolve-Path -LiteralPath $Ffmpeg).Path
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$dir=[IO.Path]::Combine($base,('Lumo-Save-Tests-'+[guid]::NewGuid().ToString('N')))
[IO.Directory]::CreateDirectory($dir) | Out-Null
try{
 $exe=Join-Path $dir 'VideoSavingTests.exe'
 $sources='Studio.cs','Capture.cs','AudioCapture.cs','Compress.cs','Hotkeys.cs' | ForEach-Object {Join-Path $root $_}
 & $csc /nologo /r:Accessibility.dll /codepage:65001 /target:exe /main:VideoSavingTests "/out:$exe" $sources (Join-Path $PSScriptRoot 'VideoSavingTests.cs')
 if($LASTEXITCODE -ne 0){throw 'Compile failed'}
 & $exe $dir $Ffmpeg
 if($LASTEXITCODE -ne 0){throw 'Tests failed'}
}finally{
 $resolved=[IO.Path]::GetFullPath($dir)
 if([IO.Path]::GetDirectoryName($resolved).TrimEnd('\') -eq $base.TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^Lumo-Save-Tests-[0-9a-f]{32}$'){
   Remove-Item -LiteralPath $resolved -Recurse -Force
 }
}
