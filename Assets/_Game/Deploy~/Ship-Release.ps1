# 一键发布（启动时自动更新，用户 2026-12-04）：把 Unity 里打好的正式版（菜单 Hako/Server/Build release and
# server package，或 RoomServerBuild.BuildRelease）发布到香港服务器。在本机运行：
#   powershell -ExecutionPolicy Bypass -File Assets\_Game\Deploy~\Ship-Release.ps1 [-Version 0.1.0-261205.1200] [-Force]
#  1. 问服务器上的三个房间有没有人在玩（有人就停下，除非 -Force）
#  2. 只上传服务器还没有的文件块（Builds\Release\_chunks，8 路并行，香港线路丢包时单路很慢）
#  3. 上传清单、更新公告（notes.txt）和服务器脚本
#  4. 在服务器上运行 Update-HakoServer.ps1：拼出新版本、重启房间、打包完整游戏、最后改 latest.json
# 需要：服务器的 SSH 钥匙 %USERPROFILE%\.ssh\kaidan_server；服务器上运行过一次 Setup-Downloads.ps1。
param([string]$Version, [switch]$Force)
$ErrorActionPreference = 'Stop'
$server = 'Administrator@47.76.40.89'
$key = Join-Path $env:USERPROFILE '.ssh\kaidan_server'
$ssh = Join-Path $env:WINDIR 'System32\OpenSSH\ssh.exe'
$scp = Join-Path $env:WINDIR 'System32\OpenSSH\scp.exe'
$sshOptions = @('-i', $key, '-o', 'IdentitiesOnly=yes', '-o', 'BatchMode=yes', '-o', 'ServerAliveInterval=15')
$project = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$releases = Join-Path $project 'Builds\Release'
$store = Join-Path $releases '_chunks'
$parts = 8

function Say([string]$text) { Write-Host $text -ForegroundColor Cyan }

# 在服务器上运行一段 PowerShell，返回它的输出（中文用 UTF-8）。
function Invoke-Server([string]$script) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes(
        '[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ProgressPreference = ''SilentlyContinue''; ' + $script))
    $old = [Console]::OutputEncoding
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    try {
        $output = & $ssh @sshOptions $server "powershell -NoProfile -ExecutionPolicy Bypass -EncodedCommand $encoded"
        if ($LASTEXITCODE -ne 0) { throw "服务器上的命令失败（$LASTEXITCODE）：$($output -join "`n")" }
        return $output
    }
    finally { [Console]::OutputEncoding = $old }
}

function Send-Files([string[]]$files, [string]$remoteFolder) {
    & $scp @sshOptions -q @files "${server}:$remoteFolder" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "上传失败：$($files -join ', ')" }
}

if (-not $Version) {
    $Version = Get-ChildItem $releases -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'update\manifest.json') } |
        Sort-Object LastWriteTime | Select-Object -Last 1 -ExpandProperty Name
    if (-not $Version) { throw '没有找到打好的正式版（Builds\Release\<版本>\update\manifest.json）。先在 Unity 里打正式版。' }
}
$manifestFile = Join-Path $releases "$Version\update\manifest.json"
$manifest = Get-Content -Raw -Encoding UTF8 $manifestFile | ConvertFrom-Json
if ($manifest.version -ne $Version) { throw "清单里的版本是 $($manifest.version)" }
Say "发布 $Version"

Say '1/4 房间里有没有人'
$ask = @'
$out = @()
for ($i = 0; $i -lt 3; $i++) {
    $udp = New-Object System.Net.Sockets.UdpClient
    try {
        $udp.Client.ReceiveTimeout = 1500
        $q = New-Object byte[] 128
        [Text.Encoding]::ASCII.GetBytes('HKRS').CopyTo($q, 0); $q[4] = 1; $q[5] = 1
        [BitConverter]::GetBytes([uint32](5000 + $i)).CopyTo($q, 6)
        [void]$udp.Send($q, 128, '127.0.0.1', 7787 + $i)
        $from = New-Object System.Net.IPEndPoint ([Net.IPAddress]::Any, 0)
        $r = $udp.Receive([ref]$from)
        $out += "room$($i + 1) players=$($r[11])"
    }
    catch { $out += "room$($i + 1) silent" }
    finally { $udp.Close() }
}
$out
'@
$rooms = Invoke-Server $ask
$rooms | ForEach-Object { Write-Host "  $_" }
$busy = @($rooms | Where-Object { $_ -match 'players=([1-9]\d*)' })
if ($busy.Count -gt 0 -and -not $Force) {
    throw '有房间里有人。等他们打完再发布，或者加 -Force（房间会被重启，正在玩的人会掉线）。'
}

Say '2/4 上传服务器还没有的文件块'
$wanted = @{}
foreach ($file in $manifest.files) { foreach ($chunk in $file.chunks) { $wanted[$chunk.h] = [long]$chunk.z } }
$have = @{}
Invoke-Server 'New-Item -ItemType Directory -Force C:\HakoDownloads\chunks, C:\HakoDownloads\manifests, C:\HakoServer\Deploy, C:\HakoUpload | Out-Null; Get-ChildItem C:\HakoDownloads\chunks -Filter *.bin -Name' |
    ForEach-Object { $have[$_ -replace '\.bin$', ''] = $true }
$missing = @($wanted.Keys | Where-Object { -not $have.ContainsKey($_) } | Sort-Object)
$bytes = ($missing | ForEach-Object { $wanted[$_] } | Measure-Object -Sum).Sum
Write-Host ("  共 {0} 块，服务器已有 {1} 块，要传 {2} 块（{3:N1} MB）" -f $wanted.Count, ($wanted.Count - $missing.Count), $missing.Count, ($bytes / 1MB))
if ($missing.Count -gt 0) {
    foreach ($h in $missing) { if (-not (Test-Path (Join-Path $store "$h.bin"))) { throw "本机缺文件块 $h（Builds\Release\_chunks）" } }
    $temp = Join-Path $env:TEMP "kaidan-ship-$Version"
    if (Test-Path $temp) { Remove-Item -Recurse -Force $temp }
    New-Item -ItemType Directory -Force $temp | Out-Null
    # 按大小轮流分进 8 个 tar，每个 tar 一路 scp
    $lists = @(for ($i = 0; $i -lt $parts; $i++) { New-Object System.Collections.Generic.List[string] })
    $sizes = New-Object long[] $parts
    foreach ($h in ($missing | Sort-Object { - $wanted[$_] })) {
        $smallest = [Array]::IndexOf($sizes, ($sizes | Measure-Object -Minimum).Minimum)
        $lists[$smallest].Add("$h.bin")
        $sizes[$smallest] += $wanted[$h]
    }
    $tars = @()
    for ($i = 0; $i -lt $parts; $i++) {
        if ($lists[$i].Count -eq 0) { continue }
        $list = Join-Path $temp "part$i.txt"
        [IO.File]::WriteAllLines($list, $lists[$i])
        $tar = Join-Path $temp "part$i.tar"
        & tar.exe -cf $tar -C $store -T $list
        if ($LASTEXITCODE -ne 0) { throw "打包 part$i 失败" }
        $tars += $tar
    }
    $started = Get-Date
    $pending = [System.Collections.Generic.List[string]]$tars
    for ($round = 1; $pending.Count -gt 0; $round++) {
        if ($round -gt 5) { throw "上传多次失败：$($pending -join ', ')" }
        $jobs = foreach ($tar in $pending) {
            $arguments = ($sshOptions | ForEach-Object { if ($_ -match '\s') { "`"$_`"" } else { $_ } }) -join ' '
            Start-Process -FilePath $scp -ArgumentList "$arguments -q `"$tar`" ${server}:C:/HakoUpload/" -NoNewWindow -PassThru
        }
        $jobs | Wait-Process
        $failed = [System.Collections.Generic.List[string]]::new()
        for ($i = 0; $i -lt $pending.Count; $i++) {
            $jobs[$i].WaitForExit()
            if ($jobs[$i].ExitCode -ne 0) { $failed.Add($pending[$i]) }
        }
        $pending = $failed
        if ($pending.Count -gt 0) { Write-Host "  第 $round 轮有 $($pending.Count) 个包没传完，重传" -ForegroundColor Yellow }
    }
    $seconds = ((Get-Date) - $started).TotalSeconds
    Write-Host ("  上传完：{0:N0} 秒，{1:N0} KB/s" -f $seconds, ($bytes / 1KB / [Math]::Max(1, $seconds)))
    $names = ($tars | ForEach-Object { "'" + (Split-Path -Leaf $_) + "'" }) -join ','
    Invoke-Server "foreach (`$t in @($names)) { & tar.exe -xf (Join-Path C:\HakoUpload `$t) -C C:\HakoDownloads\chunks; if (`$LASTEXITCODE -ne 0) { throw `"解包 `$t 失败`" }; Remove-Item -Force (Join-Path C:\HakoUpload `$t) }" | Out-Null
    Remove-Item -Recurse -Force $temp
}

Say '3/4 上传清单、更新公告和服务器脚本'
Send-Files @($manifestFile) 'C:/HakoUpload/'
Invoke-Server "Move-Item -Force C:\HakoUpload\manifest.json C:\HakoDownloads\manifests\$Version.json" | Out-Null
# 更新公告（游戏的 UpdateNotes）：先放在 notes\<版本>.txt，Update-HakoServer.ps1 改 latest.json 之前才换成 notes.txt
$notesFile = Join-Path $releases "$Version\update\notes.txt"
if (Test-Path $notesFile) {
    Send-Files @($notesFile) 'C:/HakoUpload/'
    Invoke-Server "New-Item -ItemType Directory -Force C:\HakoDownloads\notes | Out-Null; Move-Item -Force C:\HakoUpload\notes.txt C:\HakoDownloads\notes\$Version.txt" | Out-Null
}
else { Write-Host '  这一版没有更新公告文件（Builds\Release\<版本>\update\notes.txt），服务器上的公告不变' -ForegroundColor Yellow }
$scripts = Join-Path $project 'Assets\_Game\Server~'
Send-Files @((Join-Path $scripts 'Update-HakoServer.ps1'), (Join-Path $scripts 'Install-HakoServer.ps1'), (Join-Path $scripts 'Run-HakoRooms.ps1')) 'C:/HakoServer/Deploy/'

Say '4/4 在服务器上安装（拼文件、重启房间、打包完整游戏，约几分钟）'
$old = [Console]::OutputEncoding
[Console]::OutputEncoding = [Text.Encoding]::UTF8
try {
    & $ssh @sshOptions $server "chcp 65001 >nul & powershell -NoProfile -ExecutionPolicy Bypass -File C:\HakoServer\Deploy\Update-HakoServer.ps1 -Version $Version"
    if ($LASTEXITCODE -ne 0) { throw "服务器上的安装失败（$LASTEXITCODE）。latest.json 没有改，玩家不会更新。" }
}
finally { [Console]::OutputEncoding = $old }
Write-Host ''
Write-Host "完成：$Version 已发布。" -ForegroundColor Green
