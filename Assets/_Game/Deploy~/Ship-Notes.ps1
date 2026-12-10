# 只更新服务器上的更新公告（游戏的 UpdateNotes，主菜单“公告”），不发新版本：改了已发布版本的公告文字之后用。在本机运行：
#   powershell -ExecutionPolicy Bypass -File Assets\_Game\Deploy~\Ship-Notes.ps1
# 把 Assets\_Game\Localization\Resources\UpdateNotes.txt 去掉还没发布的 [next] 段，换成服务器上的 notes.txt。
# 玩家下次启动游戏时读到新的文字（已经看过的那一版不会再自动弹出）。
$ErrorActionPreference = 'Stop'
$server = 'Administrator@47.76.40.89'
$key = Join-Path $env:USERPROFILE '.ssh\kaidan_server'
$ssh = Join-Path $env:WINDIR 'System32\OpenSSH\ssh.exe'
$scp = Join-Path $env:WINDIR 'System32\OpenSSH\scp.exe'
$sshOptions = @('-i', $key, '-o', 'IdentitiesOnly=yes', '-o', 'BatchMode=yes', '-o', 'ServerAliveInterval=15')
$project = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$source = Join-Path $project 'Assets\_Game\Localization\Resources\UpdateNotes.txt'

$kept = New-Object System.Collections.Generic.List[string]
$skipping = $false
foreach ($line in [IO.File]::ReadAllLines($source, [Text.Encoding]::UTF8)) {
    $trimmed = $line.Trim()
    if ($trimmed.StartsWith('[') -and $trimmed.EndsWith(']')) { $skipping = $trimmed -eq '[next]' }
    if (-not $skipping) { $kept.Add($line) }
}
$temp = Join-Path $env:TEMP 'kaidan-notes'
New-Item -ItemType Directory -Force $temp | Out-Null
$file = Join-Path $temp 'notes.txt'
[IO.File]::WriteAllText($file, ($kept -join "`n"), (New-Object Text.UTF8Encoding($true)))

& $scp @sshOptions -q $file "${server}:C:/HakoUpload/notes.txt"
if ($LASTEXITCODE -ne 0) { throw '上传失败' }
$move = 'Move-Item -Force C:\HakoUpload\notes.txt C:\HakoDownloads\notes.txt'
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($move))
& $ssh @sshOptions $server "powershell -NoProfile -ExecutionPolicy Bypass -EncodedCommand $encoded"
if ($LASTEXITCODE -ne 0) { throw '服务器上换文件失败' }
Remove-Item -Recurse -Force $temp
Write-Host '完成：服务器上的更新公告已更新。' -ForegroundColor Green
