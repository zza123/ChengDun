$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$wix = "$PSScriptRoot\build\WixSharp.wix.bin.3.14.1\tools\bin"
if((Get-FileHash 'build\WixSharp.wix.bin.3.14.1\WixSharp.wix.bin.3.14.1.nupkg').Hash -ne 'E1864FCA96756322EAA1D8AC64BB9EC2CA83ADCD25B2DA08126CAB8AD9C681F2'){throw 'WiX package hash mismatch'}
$bin="$PSScriptRoot\dist\0.6.0\ChengDun"
$components = @()
$refs = @()
$ix=0
foreach ($file in (Get-ChildItem -LiteralPath $bin -File -Recurse | Sort-Object FullName)) {
    $ix++
    $name=$file.Name
    if($name -notmatch '^[A-Za-z0-9._-]+\.(dll|exe|txt|config)$'){ throw "Unexpected file $name" }
    $directory='APPDIR'
    $source='dist\0.6.0\ChengDun\'+$name
    if($file.Directory.Name -eq 'amd64') {$directory='NATIVE';$source='dist\0.6.0\ChengDun\amd64\'+$name}
    $shortcut=''
    if ($name -eq 'ChengDun.exe') {
        $shortcut='<Shortcut Id="MenuApp" Directory="ProgramMenuFolder" Name="ChengDun" WorkingDirectory="APPDIR" Advertise="yes" Icon="Brand.exe"/>'
    }
    $components += @"
    <DirectoryRef Id="$directory">
        <Component Id="Comp$ix" Guid="*" Win64="yes"><File Id="File$ix" Name="$name" Source="$source" KeyPath="yes">$shortcut</File></Component>
    </DirectoryRef>
"@
    $refs += '<ComponentRef Id="Comp'+$ix+'"/>'
}
@"
<?xml version="1.0" encoding="utf-8"?>
<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi">
 <Product Id="*" Name="ChengDun Personal" Language="2052" Codepage="936" Version="0.6.0" Manufacturer="ChengDun" UpgradeCode="2FF6B220-34C2-499D-9B7D-30DAA0830C65">
   <Package InstallerVersion="500" Compressed="yes" InstallScope="perMachine" SummaryCodepage="936"/>
   <MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="A newer version is installed."/>
   <MediaTemplate EmbedCab="yes" CompressionLevel="high"/>
   <Icon Id="Brand.exe" SourceFile="dist\0.6.0\ChengDun\ChengDun.exe"/>
   <Property Id="ARPPRODUCTICON" Value="Brand.exe"/>
   <Directory Id="TARGETDIR" Name="SourceDir">
     <Directory Id="ProgramFiles64Folder">
       <Directory Id="APPDIR" Name="ChengDun">
         <Directory Id="NATIVE" Name="amd64"/>
       </Directory>
     </Directory>
     <Directory Id="ProgramMenuFolder"/>
   </Directory>
   $($components -join [Environment]::NewLine)
   <Feature Id="Complete" Title="ChengDun" Level="1">$($refs -join '')</Feature>
   <UIRef Id="WixUI_Minimal"/>
   <WixVariable Id="WixUILicenseRtf" Value="build\Notice.rtf"/>
 </Product>
</Wix>
"@ | Set-Content -Encoding utf8 'build\installer.wxs'
$notice=Get-Content -LiteralPath 'docs\安装提示.txt' -Encoding utf8 -Raw
$chars=foreach($c in $notice.ToCharArray()) {
    if([int]$c -eq 10){'\par '}
    elseif([int]$c -gt 127){'\u'+([int]$c-([int]([int]$c -gt 32767)*65536))+'?'}
    elseif([int]$c -ge 32){[string]$c}
}
('{\rtf1\ansi\deff0{\fonttbl{\f0 Microsoft YaHei UI;}}\uc1\f0\fs19 '+($chars -join '')+'}') | Set-Content -Encoding ascii 'build\Notice.rtf'
& "$wix\candle.exe" -nologo -arch x64 -out 'build\installer.wixobj' 'build\installer.wxs'
if($LASTEXITCODE){throw 'WiX compilation failed'}
& "$wix\light.exe" -nologo -sval -spdb -ext "$wix\WixUIExtension.dll" -cultures:zh-cn -out 'dist\ChengDun-0.6.0-x64.msi' 'build\installer.wixobj'
if($LASTEXITCODE){throw 'WiX linking failed'}
Compress-Archive -LiteralPath $bin -DestinationPath 'dist\ChengDun-0.6.0-portable.zip' -Force
Get-ChildItem -Path 'dist\*.msi','dist\*.zip' | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.Name } | Set-Content -Encoding ascii 'dist\SHA256SUMS.txt'
Get-Content dist\SHA256SUMS.txt
