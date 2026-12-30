$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
& .\solve.ps1 0
$cap=Get-Content results\license_capabilities.json -Encoding utf8 -Raw|ConvertFrom-Json
if(!$cap.turbulence){throw 'CFD required'}
# Bound COMSOL memory pressure. Every solver writes its own GUID-scoped log.
$queue=New-Object System.Collections.Queue
foreach($caseId in 6,3,7,4,8,5,2,1){$queue.Enqueue($caseId)}
$running=@{}
$problems=@()
while($queue.Count -or $running.Count){
 while($queue.Count -and $running.Count -lt 4){
  $ix=$queue.Dequeue()
  $running[$ix]=Start-Process -WindowStyle Hidden -PassThru -FilePath powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File solve.ps1 $ix" -RedirectStandardOutput "logs\job$ix.out" -RedirectStandardError "logs\job$ix.err"
  $null=$running[$ix].Handle
 }
 Start-Sleep -Seconds 2
 foreach($ix in @($running.Keys)){
  $p=$running[$ix]
  if(!$p.HasExited){continue}
  $p.WaitForExit()
  Get-Content "logs\job$ix.out" -Tail 1
  if($p.ExitCode -ne 0 -or (Get-Item "logs\job$ix.err").Length -gt 0 -or
    (Get-Content "logs\job$ix.out" -Tail 1) -notmatch 'exit=0$'){
   $problems+=$ix
   Get-Content "logs\job$ix.err"
  }
  $p.Dispose()
  $running.Remove($ix)
 }
}
if($problems){throw "Batch failures $problems"}
