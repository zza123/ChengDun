$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot -Parent)
$installer=New-Object -ComObject WindowsInstaller.Installer
$db=$installer.OpenDatabase((Resolve-Path 'dist\ChengDun-0.7.1-x64.msi').Path,0)
$dir=(Get-Item -LiteralPath 'dist\0.7.1\ChengDun').FullName
$view=$db.OpenView("SELECT Value FROM Property WHERE Property = 'ProductVersion'")
$view.Execute()
$productVersion=$view.Fetch().StringData(1)
$view.Close()
if (!(Test-Path -LiteralPath "$dir\ChengDun.Mcp.exe" -PathType Leaf)) {throw "Missing MCP host"}
$appVersion=[Reflection.AssemblyName]::GetAssemblyName("$dir\ChengDun.exe").Version.ToString(3)
if ($productVersion -ne '0.7.1' -or $appVersion -ne $productVersion) {throw "Version mismatch: $productVersion / $appVersion"}
Write-Output "PASS MSI and application versions ($productVersion)"
$list=@(Get-ChildItem -LiteralPath $dir -File -Recurse)
$view=$db.OpenView('SELECT * FROM File')
$view.Execute()
$count=0
while($null -ne ($row=$view.Fetch())) {
    $name=$row.StringData(3).Split('|')[-1]
    $matchesInBin=@($list | Where-Object { $_.Name -eq $name -and $_.Length -eq $row.IntegerData(4) })
    if ($matchesInBin.Count -ne 1) { throw "MSI file differs $name" }
    $count++
}
$view.Close()
if ($count -ne $list.Count) {throw "MSI file count mismatch"}
$view=$db.OpenView('SELECT * FROM Shortcut')
$view.Execute()
if($null -eq $view.Fetch()){throw 'Shortcut missing'}
$view.Close()
Write-Output "PASS MSI file names and sizes ($count), shortcut exists"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path 'dist\ChengDun-0.7.1-portable.zip').Path)
try{
    $entries=@($zip.Entries | Where-Object { $_.Name })
    if ($entries.Count -ne $list.Count) {throw 'ZIP file count mismatch'}
    foreach($f in $list) {
        $expected=$f.FullName.Substring((Split-Path $dir -Parent).Length+1).Replace('\','/')
        $e=$entries | Where-Object { $_.FullName.Replace('\','/') -eq $expected }
        if(!$e){throw "Missing portable file $expected"}
        $stream=$e.Open()
        try{
            $hash=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
            if($hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash){throw "ZIP hash mismatch $expected"}
        }finally{$stream.Dispose()}
    }
    Write-Output "PASS ZIP per-file SHA256 ($count)"
}finally{$zip.Dispose()}
foreach($line in Get-Content -LiteralPath 'dist\SHA256SUMS.txt') {
    $hash,$file=$line -split '\s+'
    if((Get-FileHash -LiteralPath "dist\$file").Hash -ne $hash){throw 'Artifact digest mismatch'}
}
Write-Output 'PASS package digest list'
