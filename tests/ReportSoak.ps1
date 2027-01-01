param(
    [Parameter(Mandatory=$true)][string]$Directory,
    [int]$WatchProcess=0
)
$ErrorActionPreference='Stop'
$dir=(Get-Item -LiteralPath $Directory).FullName
$csv=Join-Path $dir 'metrics.csv'
$html=Join-Path $dir 'trend.html'
$invariant=[Globalization.CultureInfo]::InvariantCulture

function Format-SoakValue([double]$n){$n.ToString('0.##',$invariant)}
function Get-SoakMedian([double[]]$values){
    $ordered=@($values | Sort-Object)
    $middle=[int][Math]::Floor($ordered.Count/2)
    if($ordered.Count%2){return $ordered[$middle]}
    return ($ordered[$middle-1]+$ordered[$middle])/2
}
function Get-SoakElapsed([double]$value){
    $span=[TimeSpan]::FromSeconds($value)
    return ('{0:00}:{1:00}:{2:00}' -f [int][Math]::Floor($span.TotalHours),$span.Minutes,$span.Seconds)
}

function New-SoakPlot($points,[string]$field,[string]$label,[string]$unit,[string]$color){
    $stats=$points | Measure-Object -Property $field -Minimum -Maximum
    $low=$stats.Minimum
    $high=$stats.Maximum
    $range=[math]::Max(1.0,($high-$low)*1.15)
    $mid=($high+$low)/2
    $seconds=[math]::Max(1.0,$points[-1].seconds)
    $path=New-Object Text.StringBuilder
    $prior=$null
    foreach($p in $points){
        $x=Format-SoakValue (10+780*$p.seconds/$seconds)
        $y=Format-SoakValue (65-108*($p.$field-$mid)/$range)
        $action=if($null -eq $prior -or ($p.seconds-$prior.seconds) -ge 120){'M'}else{'L'}
        [void]$path.Append("$action$x $y ")
        $prior=$p
    }
    $change='尚无足够记录比较趋势'
    if($points.Count -ge 12){
        $n=[int][Math]::Min(30,[Math]::Floor($points.Count/3))
        $head=Get-SoakMedian ($points[0..($n-1)].$field)
        $tail=Get-SoakMedian ($points[(-$n)..(-1)].$field)
        $change="首尾各 $n 个记录点的中位数　$(Format-SoakValue $head) → $(Format-SoakValue $tail) $unit"
    }
    return @"
<section>
  <div class="row"><h2>$label</h2><strong>$(Format-SoakValue $points[-1].$field) $unit</strong></div>
  <div class="row caption"><span>最低 $(Format-SoakValue $low)　最高 $(Format-SoakValue $high)</span><span>$change</span></div>
  <svg viewBox="0 0 800 130" role="img" aria-label="$label">
    <path d="M10 12H790 M10 65H790 M10 119H790" stroke="#deebe9" stroke-dasharray="5 5"/>
    <path d="$path" stroke="$color" stroke-width="2" stroke-linejoin="round" fill="none"/>
    <circle cx="$x" cy="$y" r="4" fill="$color"/>
  </svg>
  <div class="row caption"><span>00:00:00</span><span>$(Get-SoakElapsed $points[-1].seconds)</span></div>
</section>
"@
}
function Write-SoakTrend {
    $version='未知版本'
    $versionPath=Join-Path $dir 'version.txt'
    if(Test-Path -LiteralPath $versionPath){
        $v=(Get-Content -LiteralPath $versionPath -Raw -Encoding UTF8).Trim()
        if($v -match '^[0-9]+(\.[0-9]+){1,3}$'){$version=$v}
    }
    $lines=@(Get-Content -LiteralPath $csv -Encoding UTF8)
    $columns='elapsed_sec,samples,working_set_mib,private_mib,managed_mib,avg_cpu_percent,handles,timeline,baseline'
    if(!$lines.Count -or ($lines[0] -ne $columns -and $lines[0] -ne ($columns+',interval_sec,max_interval_sec,long_gaps'))){throw 'Unsupported metrics header'}
    $width=$lines[0].Split(',').Count
    $skipped=0
    $prev=$null
    $gaps=New-Object 'System.Collections.Generic.List[string]'
    $maxInterval=0.0
    $points=@(for($i=1;$i -lt $lines.Count;$i++){
        $cells=$lines[$i].Split(',')
        if($cells.Count -ne $width -or @($cells -notmatch '^[0-9]{1,10}(\.[0-9]{1,6})?$').Count -gt 0 -or
           $cells[1] -notmatch '^\d+$' -or $cells[6] -notmatch '^\d+$'){$skipped++;continue}
        $p=[pscustomobject]@{
            seconds=[double]::Parse($cells[0],$invariant);samples=[long]$cells[1]
            working=[double]::Parse($cells[2],$invariant);mem=[double]::Parse($cells[3],$invariant)
            managed=[double]::Parse($cells[4],$invariant);cpu=[double]::Parse($cells[5],$invariant)
            handles=[long]$cells[6]
        }
        if($null -ne $prev){
            if($p.seconds -lt $prev.seconds -or $p.samples -le $prev.samples){$skipped++;continue}
            $gap=$p.seconds-$prev.seconds
            $maxInterval=[Math]::Max($maxInterval,$gap)
            if($gap -ge 120){
                $gaps.Add("$(Get-SoakElapsed $prev.seconds) — $(Get-SoakElapsed $p.seconds)　$(Format-SoakValue $gap) 秒")
            }
        }
        $prev=$p
        $p
    })
    if($points.Count -eq 0){throw 'No complete samples'}
    $last=$points[-1]
    $state='暂无结束标记'
    $statusPath=Join-Path $dir 'status.txt'
    if(Test-Path -LiteralPath $statusPath){
        $status=Get-Content $statusPath -Encoding UTF8 -Raw
        $state='结束标记与记录不一致'
        if($status -match '^(FINISHED|INCOMPLETE|STOPPED) seconds=([0-9]{1,10}(?:\.[0-9]+)?) samples=([0-9]{1,10})\b' -and
            [long]$Matches[3] -eq $last.samples -and
            [Math]::Abs([double]::Parse($Matches[2],$invariant)-$last.seconds) -lt 3){
            $state=@{FINISHED='达到计划时长';INCOMPLETE='采样不足';STOPPED='提前停止'}[$Matches[1]]
        }
    }elseif(((Get-Date)-(Get-Item -LiteralPath $csv).LastWriteTime).TotalSeconds -gt 180){
        $state='采样过期，未确认完成'
    }
    $notes=if($gaps.Count){'<br>'+($gaps -join '<br>')}else{''}
    $stamp=Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $body=@"
<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>澄盾 $version · 合成回放趋势</title>
<style>
body{background:#eff4f8;color:#18374a;font:15px/1.7 "Microsoft YaHei UI",sans-serif;margin:0}main{max-width:890px;margin:auto;padding:26px 16px}
header,section{padding:18px 24px;border-radius:12px;margin:0 0 14px;background:white}header{background:#123c44;color:#eafffb}
h1,h2,p{margin:0}h1{font-size:26px}h2,strong{font-size:18px}.row{display:flex;justify-content:space-between;gap:6px;flex-wrap:wrap}
.caption,footer{font-size:13px;color:#526879}svg{width:100%;display:block}header strong{color:#91edcf}.note{color:#875018}
</style><main>
<header><div class="row"><span>澄盾 $version　/　WPF 合成回放</span><span>$stamp</span></div>
<div class="row"><h1>$(Get-SoakElapsed $last.seconds)　$state</h1><strong>$($last.samples) 轮采样</strong></div>
<p>累计平均 CPU　$($last.cpu.ToString('0.000',$invariant)) %　　有效记录 $($points.Count) 行　　跳过 $skipped 行</p></header>
<section class="note">相邻记录最长间隔 $(Format-SoakValue $maxInterval) 秒　·　至少 120 秒的间隔 $($gaps.Count) 次$notes</section>
$(New-SoakPlot $points 'mem' '进程私有内存' 'MiB' '#00796a')
$(New-SoakPlot $points 'handles' '进程句柄' '个' '#225ba8')
$(New-SoakPlot $points 'working' '工作集' 'MiB' '#a05818')
$(New-SoakPlot $points 'managed' '托管内存' 'MiB' '#7858ac')
<footer>横轴为回放累计时间，纵轴按各项观测范围缩放。正常情况下约每分钟记录一次，长间隔处断线。开头可能包含预热分配，首尾差值不能直接判定泄漏。CPU 按全部逻辑处理器折算。合成回放不代表真实采集开销。</footer>
</main></html>
"@
    $tmp=$html+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    try{
        [IO.File]::WriteAllText($tmp,$body,[Text.UTF8Encoding]::new($false))
        if([IO.File]::Exists($html)){[IO.File]::Replace($tmp,$html,[System.Management.Automation.Language.NullString]::Value)}else{[IO.File]::Move($tmp,$html)}
    }finally{if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp -Force}}
}
$runner=if($WatchProcess -gt 0){Get-Process -Id $WatchProcess -ErrorAction SilentlyContinue}
while($null -ne $runner -and !$runner.HasExited){
    Write-SoakTrend
    if($runner.WaitForExit(60000)){break}
}
Write-SoakTrend
Write-Output $html
