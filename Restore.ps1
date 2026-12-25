param([string]$BackupFile, [switch]$VerifyOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$backupDir=Join-Path $env:LOCALAPPDATA 'FufuLauncher.Backups'
if(!$BackupFile){ $BackupFile=(Get-ChildItem -LiteralPath $backupDir -File -Filter 'data-*.dpapi' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }
if(!$BackupFile){ throw '未找到备份。' }
$target=Join-Path $env:LOCALAPPDATA 'FufuLauncher.Local'
$staging=Join-Path $env:LOCALAPPDATA ('FufuLauncher.Restore.'+[guid]::NewGuid().ToString('N'))
if(!$VerifyOnly){
 if(Get-Process -Name FufuLauncher -ErrorAction SilentlyContinue){throw '请先从托盘退出芙芙。'}
 if(Test-Path -LiteralPath $target){throw '本地版数据目录已存在。请先在文件管理器中将它改名保留，再执行恢复。'}
}
$stream=$null
$zip=$null
$reader=[IO.BinaryReader]::new([IO.File]::OpenRead($BackupFile))
try {
 $stream=[IO.FileStream]::new("$staging.zip",[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None,65536,[IO.FileOptions]::DeleteOnClose)
 if([Text.Encoding]::ASCII.GetString($reader.ReadBytes(8)) -eq 'FLBK0002'){
  $entropy=[byte[]]::new(25)
  $id=$reader.ReadBytes(16)
  if($id.Length -ne 16){throw '备份头不完整。'}
  $id.CopyTo($entropy,0)
  [long]$index=0
  do {
   $length=$reader.ReadInt32()
   if($length -eq 0 -or $length -lt -9MB -or $length -gt 9MB){throw '备份分块长度异常。'}
   $last=$length -lt 0
   $size=[Math]::Abs($length)
   $blob=$reader.ReadBytes($size)
   if($blob.Length -ne $size){throw '备份内容不完整。'}
   [BitConverter]::GetBytes([long]$index).CopyTo($entropy,16)
   $entropy[24]=[byte]$last
   $bytes=[Security.Cryptography.ProtectedData]::Unprotect($blob,$entropy,[Security.Cryptography.DataProtectionScope]::CurrentUser)
   try { $stream.Write($bytes,0,$bytes.Length) } finally { [Array]::Clear($bytes,0,$bytes.Length) }
   $index++
  } until($last)
  if($reader.BaseStream.Position -ne $reader.BaseStream.Length){throw '备份末尾存在多余内容。'}
 } else {
  $reader.BaseStream.Position=0
  $bytes=[Security.Cryptography.ProtectedData]::Unprotect($reader.ReadBytes([int]$reader.BaseStream.Length),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  try { $stream.Write($bytes,0,$bytes.Length) } finally { [Array]::Clear($bytes,0,$bytes.Length) }
 }
 $stream.Position=0
 $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read)
 if(!$zip.GetEntry('LocalSettings.db')){throw '无法识别此备份。'}
 foreach($entry in $zip.Entries){
  $s=$entry.Open()
  try {$s.CopyTo([IO.Stream]::Null)} finally {$s.Dispose()}
 }
 if(!$VerifyOnly){
  $data=Join-Path $staging 'Data'
  [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip,$data)
  $settings=New-Item -ItemType Directory -Path (Join-Path $staging 'Settings')
  $config=@{DataDir=(Join-Path $target 'Data');CacheDir=(Join-Path $target 'Cache')} | ConvertTo-Json
  [IO.File]::WriteAllText((Join-Path $settings.FullName 'paths.json'),$config)
  if(Test-Path -LiteralPath $target){throw '目标已出现，恢复暂停。'}
  [IO.Directory]::Move($staging,$target)
  Write-Output '已恢复至本地版独立目录，原版未改动。'
 }
 Write-Output "备份校验通过，共 $($zip.Entries.Count) 项。"
} finally {
 if($zip){$zip.Dispose()}
 if($stream){$stream.Dispose()}
 $reader.Dispose()
}
