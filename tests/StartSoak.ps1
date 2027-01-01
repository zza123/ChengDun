param(
    [ValidateRange(5,86400)][int]$Seconds=86400,
    [int]$StaleSeconds=180
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$source=Join-Path $root 'build\checks'
$sourceTests=Join-Path $source 'Tests.exe'
$summarySource=Join-Path $PSScriptRoot 'SummarizeSoak.ps1'
if(!(Test-Path -LiteralPath $sourceTests -PathType Leaf)){
    throw 'Missing build\checks\Tests.exe. Build the test runner first; this script neither builds nor starts services.'
}
if(!(Test-Path -LiteralPath $summarySource -PathType Leaf)){throw 'Missing tests\SummarizeSoak.ps1'}

function Get-SoakVersion([string]$path){
    if(!$path -or !(Test-Path -LiteralPath $path -PathType Leaf)){return ''}
    if([IO.Path]::GetExtension($path) -ieq '.cs'){
        try{
            $text=Get-Content -LiteralPath $path -Raw -Encoding UTF8
            if($text -match 'AssemblyVersion\("([0-9]+\.[0-9]+\.[0-9]+)'){return $Matches[1]}
        }catch{}
        return ''
    }
    try{
        $name=[Reflection.AssemblyName]::GetAssemblyName($path)
        if($null -ne $name -and $null -ne $name.Version){
            $v=$name.Version
            if($v.Major -gt 0 -or $v.Minor -gt 0){return ('{0}.{1}.{2}' -f $v.Major,$v.Minor,$v.Build)}
        }
    }catch{}
    try{
        $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($path)
        if($info.FileMajorPart -gt 0 -or $info.FileMinorPart -gt 0){
            return ('{0}.{1}.{2}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart)
        }
    }catch{}
    return ''
}

$version=Get-SoakVersion $sourceTests
if(!$version){$version=Get-SoakVersion (Join-Path $root 'src\App.cs')}
$versionToken='run'
if($version){$versionToken=($version -replace '[^0-9A-Za-z._-]','_')}
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$buildRoot=Join-Path $root 'build'
if(!(Test-Path -LiteralPath $buildRoot -PathType Container)){New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null}
$isolated=Join-Path $buildRoot ('soak-'+$versionToken+'-'+$stamp)
$suffix=1
while(Test-Path -LiteralPath $isolated){
    $suffix++
    $isolated=Join-Path $buildRoot ('soak-'+$versionToken+'-'+$stamp+'-'+$suffix)
}
New-Item -ItemType Directory -Path $isolated -Force | Out-Null

$skip=@('build','run.log','error.log','watch.log','watch.out','summary-out.log','summary-error.log',
    'lifecycle.log','pid.txt','Observe.ps1','SummarizeSoak.ps1','summary.txt','status.txt','metrics.csv')
foreach($item in @(Get-ChildItem -LiteralPath $source -Force)){
    if($skip -contains $item.Name){continue}
    Copy-Item -LiteralPath $item.FullName -Destination $isolated -Recurse -Force
}
Copy-Item -LiteralPath $summarySource -Destination (Join-Path $isolated 'SummarizeSoak.ps1') -Force
$trendScript=Join-Path $isolated 'ReportSoak.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ReportSoak.ps1') -Destination $trendScript -Force
$isolatedTests=Join-Path $isolated 'Tests.exe'
if(!(Test-Path -LiteralPath $isolatedTests -PathType Leaf)){throw 'Isolated Tests.exe copy failed.'}

$lifecycle=Join-Path $isolated 'lifecycle.log'
function Write-Lifecycle([string]$text){
    try{Add-Content -LiteralPath $lifecycle -Value $text -Encoding UTF8}catch{}
}

$test=$null
$summary=$null
$runDir=$null
$metrics=$null
$exitCode=1
$completed=$false
$failure=$null
$startedAt=Get-Date

try{
    $runLog=Join-Path $isolated 'run.log'
    $errorLog=Join-Path $isolated 'error.log'
    $summaryOut=Join-Path $isolated 'summary-out.log'
    $summaryError=Join-Path $isolated 'summary-error.log'
    $test=Start-Process -FilePath $isolatedTests -ArgumentList ('--soak '+$Seconds) -WorkingDirectory $isolated -WindowStyle Hidden -RedirectStandardOutput $runLog -RedirectStandardError $errorLog -PassThru
    $null=$test.Handle
    Write-Lifecycle ("Started="+(Get-Date -Format o)+" Version="+$version+" TargetSeconds="+$Seconds+" Runner="+$test.Id+" Isolated="+$isolated+" Source="+$source)
    Write-Output ("Started soak "+$version+" for "+$Seconds+"s. Runner PID "+$test.Id+". Isolated directory: "+$isolated)

    $deadline=(Get-Date).AddSeconds(180)
    while($true){
        if($test.HasExited){break}
        $runRoot=Join-Path $isolated 'build'
        if(Test-Path -LiteralPath $runRoot -PathType Container){
            $dirs=@(Get-ChildItem -LiteralPath $runRoot -Directory -Filter 'soak-*' -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
            if($dirs.Count -gt 0){
                $candidate=Join-Path $dirs[0].FullName 'metrics.csv'
                if(Test-Path -LiteralPath $candidate -PathType Leaf){
                    $lines=@(Get-Content -LiteralPath $candidate -TotalCount 2 -ErrorAction SilentlyContinue)
                    if($lines.Count -ge 2 -and ($lines[1] -match '^\d')){
                        $runDir=$dirs[0].FullName
                        $metrics=$candidate
                        break
                    }
                }
            }
        }
        if((Get-Date) -gt $deadline){break}
        Start-Sleep -Milliseconds 500
    }

    if(!$runDir){
        if($test.HasExited){
            $testExit=$null
            try{$test.WaitForExit();$testExit=$test.ExitCode}catch{}
            $detail=''
            try{
                if(Test-Path -LiteralPath $errorLog -PathType Leaf){
                    $errText=(Get-Content -LiteralPath $errorLog -Raw -Encoding UTF8 -ErrorAction SilentlyContinue).Trim()
                    if($errText){$detail=' Error="'+($errText -replace '[\r\n"]+',' ')+'"'}
                }
            }catch{}
            Write-Lifecycle ("End="+(Get-Date -Format o)+" ExitCode="+$testExit+" Reason=EXITED_BEFORE_SAMPLE ElapsedSeconds="+[math]::Round(((Get-Date)-$startedAt).TotalSeconds,1)+$detail)
            $exitCode=1
        } else {
            Write-Lifecycle ("End="+(Get-Date -Format o)+" ExitCode=none Reason=STARTUP_TIMEOUT ElapsedSeconds="+[math]::Round(((Get-Date)-$startedAt).TotalSeconds,1))
            if(!$test.HasExited){$test.Kill();$test.WaitForExit()}
            try{Set-Content -LiteralPath (Join-Path $isolated 'startup-timeout.txt') -Value 'No complete sample appeared within 180 seconds.' -Encoding UTF8}catch{}
            $exitCode=1
        }
        $completed=$true
    } else {
        Write-Lifecycle ("RunDirectory="+(Get-Date -Format o)+" Directory="+$runDir)
        $psExe=Join-Path $PSHOME 'powershell.exe'
        if(!(Test-Path -LiteralPath $psExe -PathType Leaf)){$psExe=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'}
        if(!(Test-Path -LiteralPath $psExe -PathType Leaf)){$psExe=(Get-Process -Id $PID).Path}
        $summaryScript=Join-Path $isolated 'SummarizeSoak.ps1'
        $summaryArgs='-NoProfile -ExecutionPolicy Bypass -File "'+$summaryScript+'" -Directory "'+$runDir+'" -WatchProcess '+$test.Id+' -StaleSeconds '+$StaleSeconds
        $summary=Start-Process -FilePath $psExe -ArgumentList $summaryArgs -WorkingDirectory $isolated -WindowStyle Hidden -RedirectStandardOutput $summaryOut -RedirectStandardError $summaryError -PassThru
        $null=$summary.Handle
        Write-Lifecycle ("Summary="+(Get-Date -Format o)+" Process="+$summary.Id+" Script="+$summaryScript+" Directory="+$runDir)
        Write-Output ("Summary PID "+$summary.Id+". Run directory: "+$runDir)

        $summaryRestarts=0
        $staleNoted=$false
        $nextStaleCheck=(Get-Date).AddSeconds(5)
        while(!$test.HasExited){
            if($null -ne $summary -and $summary.HasExited){
                $summaryCode=$null
                try{$summary.WaitForExit();$summaryCode=$summary.ExitCode}catch{}
                Write-Lifecycle ("SummaryExit="+(Get-Date -Format o)+" ExitCode="+$summaryCode)
                $statusPath=Join-Path $runDir 'status.txt'
                if(!(Test-Path -LiteralPath $statusPath) -and $summaryRestarts -lt 3){
                    $summaryRestarts++
                    $summary=Start-Process -FilePath $psExe -ArgumentList $summaryArgs -WorkingDirectory $isolated -WindowStyle Hidden -RedirectStandardOutput $summaryOut -RedirectStandardError $summaryError -PassThru
                    $null=$summary.Handle
                    Write-Lifecycle ("SummaryRestart="+(Get-Date -Format o)+" Process="+$summary.Id)
                } else {$summary=$null}
            }
            if((Get-Date) -ge $nextStaleCheck -and $null -ne $metrics){
                $nextStaleCheck=(Get-Date).AddSeconds(30)
                try{
                    if(Test-Path -LiteralPath $metrics -PathType Leaf){
                        $age=((Get-Date)-(Get-Item -LiteralPath $metrics).LastWriteTime).TotalSeconds
                        if($age -gt $StaleSeconds){
                            if(!$staleNoted){
                                Write-Lifecycle ("StaleSample="+(Get-Date -Format o)+" AgeSeconds="+[math]::Round($age,1)+" Threshold="+$StaleSeconds)
                                $staleNoted=$true
                            }
                        } else {$staleNoted=$false}
                    }
                }catch{}
            }
            Start-Sleep -Seconds 2
        }

        $testExit=$null
        try{$test.WaitForExit();$testExit=$test.ExitCode}catch{}
        $deadline=(Get-Date).AddSeconds(120)
        while($null -ne $summary -and !$summary.HasExited -and (Get-Date) -lt $deadline){Start-Sleep -Milliseconds 500}
        if($null -ne $summary -and !$summary.HasExited){
            Write-Lifecycle ("SummaryTimeout="+(Get-Date -Format o)+" Process="+$summary.Id)
            try{$summary.Kill()}catch{}
        }
        $summaryCode=$null
        if($null -ne $summary){
            try{$summary.WaitForExit();$summaryCode=$summary.ExitCode}catch{}
            Write-Lifecycle ("SummaryEnd="+(Get-Date -Format o)+" ExitCode="+$summaryCode)
        }

        $statusText=''
        $statusPath=Join-Path $runDir 'status.txt'
        if(Test-Path -LiteralPath $statusPath -PathType Leaf){
            try{$statusText=(Get-Content -LiteralPath $statusPath -Raw -Encoding UTF8).Trim()}catch{}
        }
        $reason='EXITED_WITHOUT_STATUS'
        if($statusText -match '^(FINISHED|STOPPED|INCOMPLETE)(\s|$)'){$reason=$Matches[1]}
        if($reason -eq 'FINISHED' -and $null -ne $testExit -and $testExit -eq 0 -and $summaryCode -eq 0 -and $null -ne $summaryCode){$exitCode=0}
        elseif($reason -eq 'STOPPED' -or $reason -eq 'INCOMPLETE'){$exitCode=2}
        else{$exitCode=1}
        $cleanStatus=($statusText -replace '\s+',' ')
        $elapsedText=[math]::Round(((Get-Date)-$startedAt).TotalSeconds,1)
        Write-Lifecycle ("End="+(Get-Date -Format o)+" ExitCode="+$testExit+" Reason="+$reason+" TargetSeconds="+$Seconds+" ElapsedSeconds="+$elapsedText+" Status=`""+$cleanStatus+"`"")
        $completed=$true
    }
} catch {
    $failure=$_.Exception.Message
    throw
} finally {
    if(!$completed){
        $kind='INTERRUPTED'
        if($failure){$kind='ERROR'}
        $stoppedBy='none'
        if($runDir){
            try{
                Set-Content -LiteralPath (Join-Path $runDir 'stop.txt') -Value '' -Encoding ASCII
                $stoppedBy='stop.txt'
            }catch{}
        }
        if($null -ne $test -and !$test.HasExited){
            $waitUntil=(Get-Date).AddSeconds(10)
            while(!$test.HasExited -and (Get-Date) -lt $waitUntil){Start-Sleep -Milliseconds 500}
            if(!$test.HasExited){
                try{$test.Kill()}catch{}
                if($stoppedBy -eq 'none'){$stoppedBy='Stop-Process'}
            }
        }
        if($null -ne $summary){
            $waitUntil=(Get-Date).AddSeconds(10)
            while(!$summary.HasExited -and (Get-Date) -lt $waitUntil){Start-Sleep -Milliseconds 500}
            if(!$summary.HasExited){
                try{$summary.Kill()}catch{}
            }
        }
        $runnerExit='none'
        if($null -ne $test){
            try{
                if($test.HasExited){$test.WaitForExit();$runnerExit=[string]$test.ExitCode}
            }catch{}
        }
        $detail=''
        if($failure){$detail=' Failure="'+($failure -replace '"',"'")+'"'}
        $elapsedText=[math]::Round(((Get-Date)-$startedAt).TotalSeconds,1)
        Write-Lifecycle ("Interrupted="+(Get-Date -Format o)+" Reason="+$kind+" Stop="+$stoppedBy+" RunnerExit="+$runnerExit+" ElapsedSeconds="+$elapsedText+$detail)
    }
}

if($completed){
    if($runDir){
        try{
            $trendPath=& $trendScript -Directory $runDir
            Write-Output ("Trend report: "+$trendPath)
        }catch{Write-Warning 'Trend report unavailable. Inspect metrics.csv.'}
        $summaryPath=Join-Path $runDir 'summary.txt'
        if(Test-Path -LiteralPath $summaryPath -PathType Leaf){
            try{Get-Content -LiteralPath $summaryPath -Encoding UTF8 | Write-Output}catch{}
        }
    }
    Write-Output ("Lifecycle log: "+$lifecycle)
}
exit $exitCode
