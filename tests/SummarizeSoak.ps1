param(
    [Parameter(Mandatory=$true)][string]$Directory,
    [int]$WatchProcess=0,
    [int]$StaleSeconds=180,
    [double]$LongGapSeconds=120
)
$ErrorActionPreference='Stop'
$dir=(Get-Item -LiteralPath $Directory).FullName
$csv=Join-Path $dir 'metrics.csv'
$status=Join-Path $dir 'status.txt'
$report=Join-Path $dir 'summary.txt'
if(!(Test-Path -LiteralPath $csv)){throw 'Missing metrics.csv'}

function Get-SoakVersion([string]$startDir){
    $candidates=@()
    $cursor=$null
    try{$cursor=Get-Item -LiteralPath $startDir -ErrorAction Stop}catch{$cursor=$null}
    for($depth=0;$depth -lt 6 -and $null -ne $cursor;$depth++){
        $base=$cursor.FullName
        $candidates+=(Join-Path $base 'Tests.exe')
        $candidates+=(Join-Path $base 'ChengDun.exe')
        $checks=Join-Path $base 'build'
        $candidates+=(Join-Path $checks 'checks\Tests.exe')
        $candidates+=(Join-Path $checks 'checks\ChengDun.exe')
        $candidates+=(Join-Path $base 'src\App.cs')
        $cursor=$cursor.Parent
    }
    $root=Split-Path -Parent $PSScriptRoot
    $candidates+=(Join-Path $root 'build\checks\Tests.exe')
    $candidates+=(Join-Path $root 'src\App.cs')
    foreach($path in $candidates){
        if(!$path -or !(Test-Path -LiteralPath $path -PathType Leaf)){continue}
        if([IO.Path]::GetExtension($path) -ieq '.cs'){
            try{
                $text=Get-Content -LiteralPath $path -Raw -Encoding UTF8
                if($text -match 'AssemblyVersion\("([0-9]+\.[0-9]+\.[0-9]+)'){return $Matches[1]}
            }catch{}
            continue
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
    }
    return ''
}

function Convert-SoakNumber([string]$text){
    if($null -eq $text){return 0.0}
    try{return [double]::Parse($text.Trim(),[System.Globalization.NumberStyles]::Float,[System.Globalization.CultureInfo]::InvariantCulture)}catch{return 0.0}
}

function Test-SoakRow($row){
    if($null -eq $row){return $false}
    foreach($name in @('elapsed_sec','samples','working_set_mib','private_mib','managed_mib','avg_cpu_percent','handles','timeline','baseline')){
        $prop=$row.PSObject.Properties[$name]
        if($null -eq $prop -or $null -eq $prop.Value){return $false}
        if(([string]$prop.Value).Trim().Length -eq 0){return $false}
    }
    foreach($name in @('samples','handles','timeline','baseline')){
        $prop=$row.PSObject.Properties[$name]
        if(([string]$prop.Value) -notmatch '^\d+$'){return $false}
    }
    foreach($name in @('elapsed_sec','working_set_mib','private_mib','managed_mib','avg_cpu_percent')){
        $prop=$row.PSObject.Properties[$name]
        if(([string]$prop.Value) -notmatch '^-?\d+(\.\d+)?$'){return $false}
    }
    return $true
}

function Write-SoakReport([string]$path,[string[]]$lines){
    $tmp=$path+'.tmp'
    try{
        $lines | Set-Content -LiteralPath $tmp -Encoding UTF8
        Copy-Item -LiteralPath $tmp -Destination $path -Force
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }catch{
        try{$lines | Set-Content -LiteralPath $path -Encoding UTF8}catch{}
    }
}

$version=''
$versionFile=Join-Path $dir 'version.txt'
if(Test-Path -LiteralPath $versionFile -PathType Leaf){
    try{
        $text=(Get-Content -LiteralPath $versionFile -Raw -Encoding UTF8).Trim()
        if($text -match '^[0-9]+(\.[0-9]+){1,3}$'){$version=$text}
    }catch{}
}
if(!$version){$version=Get-SoakVersion $dir}
if($version){$title='澄盾 '+$version+' 预览   /   WPF 合成数据长测'}
else{$title='澄盾 预览   /   WPF 合成数据长测'}

$watch=$null
$watchRequested=$WatchProcess -gt 0
if($WatchProcess -gt 0){
    $watch=Get-Process -Id $WatchProcess -ErrorAction SilentlyContinue
    if($watch -and $watch.ProcessName -ne 'Tests'){throw 'Expected the ChengDun test runner'}
}

$rows=@()
do {
    $ended=$true
    if($null -ne $watch){
        try{$ended=$watch.HasExited}catch{$ended=$true}
    }
    $statusExists=Test-Path -LiteralPath $status
    $readError=''
    try{
        $imported=@(Import-Csv -LiteralPath $csv)
        $complete=@()
        foreach($item in $imported){if(Test-SoakRow $item){$complete+=$item}}
        $rows=$complete
    }catch{
        $readError=$_.Exception.Message
    }
    $sampleAge=$null
    if(Test-Path -LiteralPath $csv -PathType Leaf){
        try{
            $sampleAge=((Get-Date)-(Get-Item -LiteralPath $csv).LastWriteTime).TotalSeconds
            if($sampleAge -lt 0){$sampleAge=0}
        }catch{$sampleAge=$null}
    }
    $stale=($watchRequested -and $null -ne $watch -and !$ended -and !$statusExists -and $null -ne $sampleAge -and $sampleAge -gt $StaleSeconds)

    $lines=@()
    $lines+=$title
    $lines+=('统计时间   '+(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
    if($rows.Count -gt 0){
        $last=$rows[-1]
        $peak=0.0
        foreach($row in $rows){
            $value=Convert-SoakNumber ([string]$row.working_set_mib)
            if($value -gt $peak){$peak=$value}
        }
        $peakText=('{0:F2}' -f $peak)
        $baselineText=[string]$last.baseline
        if($baselineText -match '^\d+$' -and [int]$baselineText -ge 4096){$baselineText=$baselineText+' 条（容量已满）'}
        else{$baselineText=$baselineText+' 条'}
        $lines+=('累计秒数   '+$last.elapsed_sec+'     采样轮数   '+$last.samples)
        $lines+=('进程工作集   '+$last.working_set_mib+' MiB     采样峰值   '+$peakText+' MiB')
        $lines+=('进程私有内存   '+$last.private_mib+' MiB     句柄数   '+$last.handles)
        $lines+=('累计平均 CPU   '+$last.avg_cpu_percent+' %   （按全部逻辑处理器折算）')
        $lines+=('时间线   '+$last.timeline+' 条     基线   '+$baselineText)
        $interval=$last.PSObject.Properties['interval_sec']
        $maximum=$last.PSObject.Properties['max_interval_sec']
        $gaps=$last.PSObject.Properties['long_gaps']
        if($null -ne $interval -or $null -ne $maximum -or $null -ne $gaps){
            $recentText='—'
            if($null -ne $interval){$recentText=[string]$interval.Value}
            $maxText='—'
            if($null -ne $maximum){$maxText=[string]$maximum.Value}
            $gapLine='采样间隔   最近 '+$recentText+' 秒     最长 '+$maxText+' 秒'
            if($null -ne $gaps){$gapLine+='     长间隔 '+[string]$gaps.Value+' 次'}
            $lines+=$gapLine
            $maxValue=0.0
            if($null -ne $maximum){$maxValue=Convert-SoakNumber ([string]$maximum.Value)}
            $longCount=0
            if($null -ne $gaps){$longCount=[int](Convert-SoakNumber ([string]$gaps.Value))}
            if($maxValue -gt $LongGapSeconds -or $longCount -gt 0){
                $limitText=$LongGapSeconds.ToString('0.#',[System.Globalization.CultureInfo]::InvariantCulture)
                $lines+=('检测到超过 '+$limitText+' 秒的长采样间隔。可能来自系统休眠、挂起或高负载；已写入的采样仍保留。')
            }
        }
        if($stale){
            $lines+=('采样已过期   最后一行写入于 '+[math]::Round($sampleAge)+' 秒前（阈值 '+$StaleSeconds+' 秒），被监控进程仍在运行。以下数据为最后一次成功采样，不代表当前状态。')
        } elseif($readError -ne ''){
            $lines+=('本轮读取 metrics.csv 失败，显示上次成功读取的数据：'+$readError)
        }
    } else {
        $lines+='尚无完整采样。'
        if($readError -ne ''){$lines+=('读取 metrics.csv 失败：'+$readError)}
        if($stale){
            $lines+=('采样已过期   已有 '+[math]::Round($sampleAge)+' 秒没有完整采样（阈值 '+$StaleSeconds+' 秒），被监控进程仍在运行。')
        }
    }

    if($statusExists){
        try{$result=(Get-Content -LiteralPath $status -Raw -Encoding UTF8).Trim()}catch{$result='状态文件暂不可读取。'}
    } elseif($watchRequested -and $null -eq $watch){
        $result='未找到被监控的测试进程，可能已经退出。请检查错误日志或 lifecycle.log。'
    } elseif($watchRequested -and $ended){
        $result='进程已退出，未写入完成标记。请检查错误日志或 lifecycle.log。'
    } else {
        $result='尚无完成标记。'
    }
    $lines+=$result
    $lines+=''
    $lines+='FINISHED 表示到达计划时长且采样数达到预期下限，INCOMPLETE 表示采样不足，STOPPED 表示提前停止。'
    $lines+='测试不读取本机业务数据，不启用管理员监测，也不启动服务。电脑休眠或挂起会造成长采样间隔，并可能使汇总暂时显示为过期。'
    $lines+='仅为合成负载下的观测，仍需检查完整曲线和实机空闲性能。'
    Write-SoakReport $report $lines

    if($ended -or $statusExists){break}
    if($null -ne $watch){
        $waited=$false
        try{$waited=$watch.WaitForExit(60000)}catch{Start-Sleep -Milliseconds 500}
        if(!$waited){Start-Sleep -Milliseconds 200}
    } else {break}
} while($true)
Get-Content -LiteralPath $report -Encoding UTF8
