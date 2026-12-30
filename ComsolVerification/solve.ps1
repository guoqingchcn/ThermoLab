param([int]$i,[string]$suffix='')
$ErrorActionPreference='Stop'
$names=@('LicenseProbe','Case1_ConjugateTube','Case2_SupercriticalCO2','Case3_3DMicrochannel','Case1_Turbulent','Case1_Uniform','Case6_TurbulentSupercriticalCO2','Case7_BuoyancySupercriticalCO2','Case7_ZeroGravity')
$name=$names[$i]+$suffix
$runid=[guid]::NewGuid().ToString("N")
if($i -gt 0){
 $ix=if($suffix -like '_Long*'){9}elseif($i -eq 5){1}else{$i}
 $cfg=(Get-Content "props\case$ix.cfg" -Raw).Trim()
 $a=Get-Content "props\case$ix.txt"|Where-Object {$_ -notmatch '^%'}|ForEach-Object {'{'+($_ -replace ' ', ',')+'}'}
 $s=(Get-Content java\Conjugate.in -Raw).Replace('CLASSNAME',$name).Replace('RUNIDENTIFIER',$runid).Replace('CV"+id+" ','CV"+id+" '+$runid+' ').Replace('CASEID',"$i").Replace('CONFIGVALUES',$cfg).Replace('TABLEVALUES',($a -join ",\n".Replace('\n',[Environment]::NewLine)))
 if($suffix -in '_LongFine','_LongStudy'){
  # Supplementary 680 mm tube, more axial resolution near the outlet.
  $s=$s.Replace('106:166','135:214').Replace('id==6?90','id==6?30').Replace('"subdamp",0.33','"subdamp",0.23').Replace('"subiter",2','"subiter",1')
 }
 if($suffix -eq '_LongStudy'){
  $s=$s.Replace('"0.00085"','"0.0035"').Replace('0 0.4 0.75 0.97 1','0 0.4 0.7 0.92 1')
 }
 [IO.File]::WriteAllText("$pwd\java\$name.java",$s)
}
if(!(Test-Path jobs)){New-Item -ItemType Directory jobs|Out-Null}
Copy-Item "java\$name.java" "jobs\$name.java"
if(!$i){
 $probe=[IO.File]::ReadAllText("$pwd\java\$name.java").Replace('"CV "+s','"CV '+$runid+' "+s')
 [IO.File]::WriteAllText("$pwd\jobs\$name.java",$probe)
}
$bin='D:\Program Files\COMSOL\COMSOL63\Multiphysics\bin\win64'
& "$bin\comsolcompile.exe" "jobs\$name.java"
if($LASTEXITCODE -ne 0){throw "Compile failed $name"}
$start=Get-Date
$np=if($suffix){2}else{1}
$process=Start-Process -FilePath "$bin\comsolbatch.exe" -ArgumentList "-np $np -inputfile `"$pwd\jobs\$name.class`" -nosave -batchlog `"$pwd\logs\run_$name.log`"" -PassThru -WindowStyle Hidden
$timeout=if($i){1800000}else{240000}
if(!$process.WaitForExit($timeout)){throw "Timeout $name PID $($process.Id)"}
$code=$process.ExitCode
Get-Content "logs\run_$name.log" -Encoding UTF8 -Tail 12
$tag=if($i -eq 0){"CV $runid "}else{"CV$i $runid "}
$source=Get-ChildItem "$env:USERPROFILE\.comsol\v63\logs\batch*.log"|Where-Object {$_.LastWriteTime -ge $start -and $_.Name -match '^batch\d+\.log$'}|Select-String -SimpleMatch $tag -Encoding UTF8
$source.Line | Set-Content "logs\$name.$runid.source" -Encoding utf8
$raw=$source | ForEach-Object {($_.Line -split $tag,2)[1] -replace ' \[com.comsol.util\]$',''}
$raw|Set-Content "logs\$name.trace" -Encoding utf8
$raw|Select-Object -Last 5
if(!$i){
 $json=$raw|Where-Object {$_ -match '^\{"coreSolved"'}
 if($code -or !$json){throw 'Missing probe result or batch error'}
 $json|Set-Content results\license_capabilities.json -Encoding utf8
 if(!($json|ConvertFrom-Json).coreSolved){throw 'Probe failed'}
}else{
 $rows=@($raw|Where-Object {$_ -like 'ROW *'}|ForEach-Object {$_.Substring(4)})
 if($code -or $rows.Count -ne 202 -or $raw[-1] -ne 'DONE'){throw "Failed $name"}
 $model=Get-Item "jobs\$name.mph"
 if($model.LastWriteTime -lt $start -or $model.Length -lt 1024){throw "Missing fresh solution $name"}
 $dest=if($suffix){'results\extended'}else{'results\fields'}
 $modelDir=if($suffix){'results\extended'}else{'mph'}
 $grid=@($raw|Where-Object {$_ -like 'FIELD *'}|ForEach-Object {$_.Substring(6).Split(';')})
 $expected=if($i -eq 3){6161}else{16281}
 if($grid.Count -ne $expected){throw "Bad plane $name $($grid.Count)"}
 $header='x_m,y_or_z_m,z_m,T_K,speed_m_s,rho_kg_m3,w_m_s,domain'
 @($header)+$grid | Set-Content "$dest\$name.csv" -Encoding ascii
 if($i -ge 7){
  $profiles=foreach($k in 50,100,150){$grid[($k*81)..($k*81+64)]}
  @($header)+$profiles | Set-Content "results\fields\$($name)_radial.csv" -Encoding ascii
 }
 Copy-Item "jobs\$name.mph" "$modelDir\$name.mph" -Force
 @('fine,elements,seconds,z_m,m_kg_s,H_W,Tcp_K,Th_K,p_Pa,Twi_K,Qwall_W,M_N,Tmin_K,Tmax_K,supply_z_m,supply_kg_s,supply_H_W,supply_p_Pa,supply_Th_K,fluid_wall_flux_W_m2')+$rows | Set-Content "results\case${i}${suffix}_comsol.csv" -Encoding ascii
}
Write-Output "$name id=$runid start=$($start.ToString('o')) finish=$((Get-Date).ToString('o')) exit=$code"

