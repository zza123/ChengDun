param([switch]$Test,[switch]$Package,[switch]$LocalProbe)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$fw = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$bin = "$PSScriptRoot\dist\0.8.0\ChengDun"
New-Item -ItemType Directory -Force -Path $bin, "$PSScriptRoot\build" | Out-Null
$env:TEMP = "$PSScriptRoot\build"
$env:TMP = $env:TEMP
$te = 'Microsoft.Diagnostics.Tracing.TraceEvent.3.1.21'
if (!(Test-Path "packages\$te") -or ($Package -and !(Test-Path 'build\WixSharp.wix.bin.3.14.1'))) {
    $nuget = "$PSScriptRoot\build\nuget.exe"
    if (!(Test-Path $nuget)) {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://dist.nuget.org/win-x86-commandline/v6.14.0/nuget.exe' -OutFile $nuget
    }
    if ((Get-FileHash $nuget).Hash -ne '92DBED160DDEE0F64B901E907439E021211B428E57C089ECC12FC38DCC4BD9A5') { throw "NuGet integrity error" }
    if (!(Test-Path "packages\$te")) {
        & $nuget install Microsoft.Diagnostics.Tracing.TraceEvent -Version 3.1.21 -Source https://api.nuget.org/v3/index.json -OutputDirectory packages -Framework net48 -DirectDownload -NonInteractive
        if ($LASTEXITCODE) {throw "Restore failed"}
    }
    if ($Package -and !(Test-Path 'build\WixSharp.wix.bin.3.14.1')) {
        & $nuget install WixSharp.wix.bin -Version 3.14.1 -Source https://api.nuget.org/v3/index.json -OutputDirectory build -DirectDownload -NonInteractive
        if ($LASTEXITCODE) {throw "WiX restore failed"}
    }
}
$assets=@()
$notices = @('ChengDun 0.8.0 | Third-party components', 'Microsoft.Diagnostics.Tracing.TraceEvent, Copyright (c) Microsoft Corporation. MIT license.', 'https://github.com/microsoft/perfview', '')
foreach($line in Get-Content docs\packages.lock) {
    $name,$hash = $line.Split(' ')
    $p = "$PSScriptRoot\packages\"+[IO.Path]::GetFileNameWithoutExtension($name)
    if ((Get-FileHash -LiteralPath "$p\$name").Hash -ne $hash) {throw "Package integrity error $name"}
    foreach($tfm in 'net48','net472','net47','net462','net461','net46','netstandard2.0') {
        if (!(Test-Path "$p\lib\$tfm")) { continue }
        $assets += @(Get-ChildItem -Path "$p\lib\$tfm" -Filter '*.dll')
        break
    }
    $notices += $name
}
$notices += Get-Content "packages\System.Text.Json.8.0.5\LICENSE.TXT"
$notices | Set-Content -LiteralPath "$bin\ThirdPartyNotices.txt" -Encoding UTF8
$assets | Copy-Item -Destination $bin -Force
New-Item -ItemType Directory -Path "$bin\amd64" -Force | Out-Null
Copy-Item "packages\$te\build\native\amd64\KernelTraceControl.dll" "$bin\amd64" -Force
$links = foreach ($asset in $assets) {
    $a=[Reflection.AssemblyName]::GetAssemblyName($asset.FullName)
    $token=([BitConverter]::ToString($a.GetPublicKeyToken())).Replace('-','').ToLowerInvariant()
    if($token) {
        '<dependentAssembly><assemblyIdentity name="'+$a.Name+'" publicKeyToken="'+$token+'" culture="neutral"/><bindingRedirect oldVersion="0.0.0.0-'+$a.Version+'" newVersion="'+$a.Version+'"/></dependentAssembly>'
    }
}
$config='<?xml version="1.0"?><configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup><runtime><assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">'+($links -join '')+'</assemblyBinding></runtime></configuration>'
$config | Set-Content "$bin\ChengDun.exe.config" -Encoding ascii
$refs = @('System.Drawing','System.Web.Extensions','System.Security','System.Xaml','System.Management','System.Xml.Linq','System.Windows.Forms','netstandard','Microsoft.CSharp') | ForEach-Object {"/r:$fw\$_.dll"}
$refs += @('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object {"/r:$fw\WPF\$_.dll"}
$refs += "/r:$bin\Microsoft.Diagnostics.Tracing.TraceEvent.dll"
$opts = @('/nologo','/codepage:65001','/platform:x64','/optimize+','/resource:src\Shell.xaml,Shell.xaml') + $refs
& "$PSScriptRoot\icon.ps1"
Get-Content -LiteralPath 'docs\安装提示.txt' -Raw -Encoding utf8 | Set-Content "$bin\ReadMe.txt" -Encoding utf8
& "$fw\csc.exe" @opts /target:winexe /win32icon:build\shield.ico "/out:$bin\ChengDun.exe" src\*.cs
if ($LASTEXITCODE) { throw 'Compile failed' }
& "$fw\csc.exe" /nologo /codepage:65001 /platform:x64 /optimize+ /nowarn:0649 /define:MCPHOST /target:exe /r:System.Web.Extensions.dll /r:System.Security.dll "/out:$bin\ChengDun.Mcp.exe" src\LocalMcp.cs src\McpHost.cs src\Insights.cs src\Evidence.cs
if ($LASTEXITCODE) { throw 'MCP compile failed' }
Write-Output "Compiled $bin\ChengDun.exe"
if ($Test -or $LocalProbe) {
    $testBin="$PSScriptRoot\build\checks"
    New-Item -ItemType Directory -Path $testBin -Force | Out-Null
    Copy-Item -Path "$bin\*.dll" -Destination $testBin -Force
    $config | Set-Content "$testBin\Tests.exe.config" -Encoding ascii
    New-Item -ItemType Directory -Path "$testBin\amd64" -Force | Out-Null
    Copy-Item "$bin\amd64\KernelTraceControl.dll" "$testBin\amd64" -Force
    & "$fw\csc.exe" @opts /define:TEST /target:exe /main:ChengDun.Tests "/out:$testBin\Tests.exe" src\*.cs tests\*.cs
    if($LASTEXITCODE){throw 'Test compile failed'}
    if($LocalProbe){ & "$testBin\Tests.exe" --loopback }
    else { & "$testBin\Tests.exe" }
    if($LASTEXITCODE){throw 'Tests failed'}
}
if ($Package) {
    & "$PSScriptRoot\package.ps1"
    & "$PSScriptRoot\tests\VerifyPackage.ps1"
}
