param(
    [Parameter(Mandatory=$true)][string]$Directory,
    [int]$WatchProcess=0
)
$ErrorActionPreference='Stop'
$dir=(Get-Item -LiteralPath $Directory).FullName
$csv=Join-Path $dir 'metrics.csv'
$status=Join-Path $dir 'status.txt'
$report=Join-Path $dir 'summary.txt'
if(!(Test-Path -LiteralPath $csv)){throw 'Missing metrics.csv'}
$watch=$null
if($WatchProcess -gt 0){
    $watch=Get-Process -Id $WatchProcess -ErrorAction SilentlyContinue
    if($watch -and $watch.ProcessName -ne 'Tests'){throw 'Expected the ChengDun test runner'}
}
do {
    $ended=(!$watch -or $watch.HasExited)
    $raw=@(Import-Csv -LiteralPath $csv | Where-Object {$_.baseline -match '^\d+$'})
    if(!$raw.Count){throw 'No complete samples'}
    $last=$raw[-1]
    $peak=($raw | ForEach-Object {[double]$_.working_set_mib} | Measure-Object -Maximum).Maximum
    $result=if(Test-Path -LiteralPath $status){Get-Content -LiteralPath $status -Raw}
        elseif($watch -and $ended){'进程已退出，未写入完成标记。请检查错误日志。'}
        else{'尚无完成标记。'}
    $lines=@(
        '澄盾 0.6.1   /   WPF 合成数据长测'
        ('统计时间   '+(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
        ('累计秒数   '+$last.elapsed_sec+'     采样轮数   '+$last.samples)
        ('进程工作集   '+$last.working_set_mib+' MiB     采样峰值   '+$peak+' MiB')
        ('进程私有内存   '+$last.private_mib+' MiB     句柄数   '+$last.handles)
        ('累计平均 CPU   '+$last.avg_cpu_percent+' %   （按全部逻辑处理器折算）')
        ('时间线   '+$last.timeline+' 条     基线   '+$last.baseline+' 条')
        $result.Trim()
        ''
        'FINISHED 表示到达计划时长且采样数达到预期下限，INCOMPLETE 表示采样不足，STOPPED 表示提前停止。'
        '测试不读取本机业务数据，不启用管理员监测。电脑休眠会影响采样。'
        '仅为合成负载下的观测，仍需检查完整曲线和实机空闲性能。'
    )
    $lines|Set-Content -LiteralPath $report -Encoding UTF8
    if($ended -or (Test-Path -LiteralPath $status)){break}
    $null=$watch.WaitForExit(60000)
}while($true)
Get-Content -LiteralPath $report -Encoding UTF8
