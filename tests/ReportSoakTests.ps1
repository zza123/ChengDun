$ErrorActionPreference='Stop'
$root=Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
$dir=Join-Path $root ('trend-test-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $dir
$csv=Join-Path $dir 'metrics.csv'
$status=Join-Path $dir 'status.txt'
$trend=Join-Path $dir 'trend.html'
$ver=Join-Path $dir 'version.txt'
$tool=Join-Path $PSScriptRoot 'ReportSoak.ps1'
function Get-TrendFixture {
    $null=& $tool -Directory $dir
    Get-Content -LiteralPath $trend -Encoding UTF8 -Raw
}
function Assert-TrendFixture([bool]$ok,[string]$name){
    if(!$ok){throw $name}
    Write-Output "PASS $name"
}
try{
    $header='elapsed_sec,samples,working_set_mib,private_mib,managed_mib,avg_cpu_percent,handles,timeline,baseline'
    @($header,'0.1,1,60,40,11,0.20,370,0,4096','62.1,32,72.2,44,12,0.11,386,100,3040',
      '182.2,64,81,48,13,0.17,390,500,4060','182.2,64,81,48,13,0.17,390,500,4060',
      '200,80,77,54,14,0.17,399,500,','240.1,101,<script>,50,13,0.1,410,500,4060') |
        Set-Content -LiteralPath $csv -Encoding Ascii
    '<script>fake</script>' | Set-Content -LiteralPath $ver -Encoding Ascii
    $report=Get-TrendFixture
    Assert-TrendFixture ($report.Contains('跳过 3 行') -and !$report.Contains('<script>')) 'invalid, partial, duplicate and nonnumeric data ignored'
    Assert-TrendFixture ($report.Contains('120.1 秒') -and $report.Contains('间隔 1 次') -and $report.Contains('M790 ')) 'long gap isolated on legacy nine-column series'
    Assert-TrendFixture ($report.Contains('暂无结束标记') -and $report.Contains('尚无足够记录')) 'short running series does not claim a trend or completion'
    (Get-Item -LiteralPath $csv).LastWriteTime=(Get-Date).AddMinutes(-5)
    Assert-TrendFixture ((Get-TrendFixture).Contains('采样过期')) 'stale input marked'
    'STOPPED seconds=182.2 samples=64' | Set-Content -LiteralPath $status -Encoding Ascii
    Assert-TrendFixture ((Get-TrendFixture).Contains('提前停止')) 'stop reported separately'
    'INCOMPLETE seconds=182.2 samples=64' | Set-Content -LiteralPath $status -Encoding Ascii
    Assert-TrendFixture ((Get-TrendFixture).Contains('采样不足')) 'incomplete reported separately'
    'FINISHED seconds=86400.0 samples=64' | Set-Content -LiteralPath $status -Encoding Ascii
    Assert-TrendFixture ((Get-TrendFixture).Contains('不一致')) 'mismatched end marker refused'
    $lines=@($header+',interval_sec,max_interval_sec,long_gaps')
    $lines+=@(for($i=0;$i -le 1440;$i++){
        "$($i*60),$($i*30+1),80,$(50+$i),10,0.11,390,500,4096,60,60,0"
    })
    $lines|Set-Content -LiteralPath $csv -Encoding Ascii
    'FINISHED seconds=86400.0 samples=43201' |Set-Content -LiteralPath $status -Encoding Ascii
    $report=Get-TrendFixture
    Assert-TrendFixture ($report.Contains('24:00:00') -and $report.Contains('达到计划时长') -and
        $report.Contains('首尾各 30') -and $report.Contains('64.5 → 1475.5 MiB') -and
        ([regex]::Matches($report,'<svg ')).Count -eq 4) 'synthetic 24 h clock, four charts and independent window medians'
}finally{
    foreach($file in @($csv,$status,$ver,$trend)){
        if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file -Force}
    }
    [IO.Directory]::Delete($dir,$false)
}
