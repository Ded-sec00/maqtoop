$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
foreach($entry in Get-Content WINDOWS-SHA256.txt){
 $sha,$file=$entry -split '  '
 if(!(Test-Path "$file.ready")){Write-Warning "Pending $file";continue}
 if(Test-Path $file){if((Get-FileHash $file).Hash -eq $sha){continue};throw "Existing file differs: $file"}
 $out=[IO.File]::Open((Join-Path $PSScriptRoot "$file.partial"),[IO.FileMode]::CreateNew)
 try{foreach($chunk in (Get-ChildItem "$file.part*"|Sort-Object Name)){$s=$chunk.OpenRead();try{$s.CopyTo($out)}finally{$s.Dispose()}}}finally{$out.Dispose()}
 if((Get-FileHash "$file.partial").Hash -ne $sha){throw "Checksum mismatch $file"}
 Rename-Item "$file.partial" $file
 Write-Host "Verified $file"
}
