$ErrorActionPreference='Stop'
if($env:LAB -notin @('ThermoLab10')){throw 'Use build.bat'}

$env:LAB|Set-Content bin\baseline.txt -Encoding ascii
Get-ChildItem "..\$env:LAB" -File -Filter '*.cs' | Where-Object Name -NotLike '*Checks.cs' | Sort-Object Name | ForEach-Object {'"..\'+$env:LAB+'\'+$_.Name+'"'} | Set-Content bin\production.rsp -Encoding ascii
