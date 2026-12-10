# 箱女游戏服务器：发布一个新版本（启动时自动更新，用户 2026-12-04）。由本机的 Deploy~\Ship-Release.ps1 通过 SSH 运行：
# 它先把新版本缺的文件块传到 C:\HakoDownloads\chunks，把清单传到 C:\HakoDownloads\manifests\<版本>.json，
# 把这些脚本传到 C:\HakoServer\Deploy，再运行
#   powershell -File C:\HakoServer\Deploy\Update-HakoServer.ps1 -Version <版本>
#  1. 用文件块拼出新版本的游戏，并逐个核对 SHA-256
#  2. 用 Install-HakoServer.ps1 装进 C:\HakoServer\Game，重启三个房间，确认它们都用新版本应答
#  3. 打包完整游戏 KaidanClub.zip（给新玩家）
#  4. 最后才换更新公告（notes.txt）和 latest.json：玩家的游戏从这时起更新到这个版本（房间已经是新版本了）
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
$site = 'C:\HakoDownloads'
$deploy = 'C:\HakoServer\Deploy'
$work = "C:\HakoUpload\pkg-$Version"
$rooms = 3
$firstStatusPort = 7787

function Say([string]$text) { Write-Host $text -ForegroundColor Cyan }

if ($Version -notmatch '^[0-9A-Za-z.\-]+$') { throw "版本号不对：$Version" }
$manifestPath = Join-Path $site "manifests\$Version.json"
$manifest = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json
if ($manifest.version -ne $Version) { throw "清单里的版本是 $($manifest.version)，不是 $Version" }

Say "1/4 拼出 $Version（$($manifest.files.Count) 个文件）"
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
$game = Join-Path $work 'Game'
$sha = [Security.Cryptography.SHA256]::Create()
$buffer = New-Object byte[] (4MB)
foreach ($file in $manifest.files) {
    if ($file.path -match '(^|/)\.\.(/|$)' -or $file.path -match '[:\\]' -or $file.path.StartsWith('/')) { throw "不安全的路径：$($file.path)" }
    $target = Join-Path $game ($file.path -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    $out = [IO.File]::Create($target)
    $sha.Initialize()
    try {
        foreach ($chunk in $file.chunks) {
            $packed = [IO.File]::OpenRead((Join-Path $site "chunks\$($chunk.h).bin"))
            try {
                $unzip = New-Object IO.Compression.GZipStream($packed, [IO.Compression.CompressionMode]::Decompress)
                $left = [int]$chunk.n
                while ($left -gt 0) {
                    $got = $unzip.Read($buffer, 0, [Math]::Min($buffer.Length, $left))
                    if ($got -le 0) { throw "文件块太短：$($chunk.h)" }
                    $out.Write($buffer, 0, $got)
                    [void]$sha.TransformBlock($buffer, 0, $got, $null, 0)
                    $left -= $got
                }
            }
            finally { $packed.Dispose() }
        }
    }
    finally { $out.Dispose() }
    [void]$sha.TransformFinalBlock((New-Object byte[] 0), 0, 0)
    $hash = -join ($sha.Hash | ForEach-Object { $_.ToString('x2') })
    if ($hash -ne $file.sha256) { throw "拼出来的文件不对：$($file.path)" }
}
Copy-Item -Force -Path $manifestPath -Destination (Join-Path $game 'update_manifest.json')
foreach ($script in @('Install-HakoServer.ps1', 'Run-HakoRooms.ps1')) {
    Copy-Item -Force -Path (Join-Path $deploy $script) -Destination $work
}
[IO.File]::WriteAllText((Join-Path $work 'version.txt'), $Version, (New-Object Text.UTF8Encoding($false)))

Say '2/4 安装并重启房间'
& (Join-Path $work 'Install-HakoServer.ps1')

# 和游戏菜单一样询问房间（RoomStatus），要每个房间都用新版本应答。
function Ask-Room([int]$port) {
    $udp = New-Object System.Net.Sockets.UdpClient
    try {
        $udp.Client.ReceiveTimeout = 1000
        $request = New-Object byte[] 128
        [Text.Encoding]::ASCII.GetBytes('HKRS').CopyTo($request, 0)
        $request[4] = 1
        $request[5] = 1
        [BitConverter]::GetBytes([uint32]4243).CopyTo($request, 6)
        [void]$udp.Send($request, $request.Length, '127.0.0.1', $port)
        $from = New-Object System.Net.IPEndPoint ([Net.IPAddress]::Any, 0)
        $reply = $udp.Receive([ref]$from)
        $reader = New-Object IO.BinaryReader ((New-Object IO.MemoryStream ($reply, 10, ($reply.Length - 10))), [Text.Encoding]::UTF8)
        [void]$reader.ReadByte(); [void]$reader.ReadByte()
        return $reader.ReadString()
    }
    catch { return $null }
    finally { $udp.Close() }
}
$deadline = (Get-Date).AddSeconds(120)
do {
    $versions = @(for ($i = 0; $i -lt $rooms; $i++) { Ask-Room ($firstStatusPort + $i) })
    $ready = @($versions | Where-Object { $_ -eq $Version }).Count
    if ($ready -lt $rooms) { Start-Sleep -Seconds 3 }
} while ($ready -lt $rooms -and (Get-Date) -lt $deadline)
if ($ready -lt $rooms) { throw "只有 $ready 个房间用 $Version 应答（$($versions -join ', ')）。latest.json 没有改，玩家不会更新。" }

Say '3/4 打包完整游戏 KaidanClub.zip'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zipName = "KaidanClub_$Version.zip"
$zipPath = Join-Path $site $zipName
if (Test-Path "$zipPath.part") { Remove-Item -Force "$zipPath.part" }
$zip = [IO.Compression.ZipFile]::Open("$zipPath.part", [IO.Compression.ZipArchiveMode]::Create, [Text.Encoding]::UTF8)
try {
    foreach ($full in Get-ChildItem -Recurse -File $game) {
        $relative = $full.FullName.Substring($game.Length + 1) -replace '\\', '/'
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $full.FullName, "KaidanClub/$relative", [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $zip.Dispose() }
Move-Item -Force "$zipPath.part" $zipPath
for ($try = 1; ; $try++) {
    try { Copy-Item -Force $zipPath (Join-Path $site 'KaidanClub.zip'); break }
    catch { if ($try -ge 20) { throw }; Start-Sleep -Seconds 3 }   # 有人正在下载旧的
}
Get-ChildItem $site -Filter 'KaidanClub_*.zip' | Where-Object { $_.Name -ne $zipName } | Remove-Item -Force -ErrorAction SilentlyContinue

Say '4/4 更新公告和 latest.json'
# 更新公告（游戏的 UpdateNotes）：Ship-Release.ps1 传来的 notes\<版本>.txt 换成 notes.txt，和 latest.json 一起生效
$notes = Join-Path $site "notes\$Version.txt"
if (Test-Path $notes) {
    Copy-Item -Force $notes (Join-Path $site 'notes.txt.part')
    Move-Item -Force (Join-Path $site 'notes.txt.part') (Join-Path $site 'notes.txt')
}
$latest = [ordered]@{ version = $Version; manifest = "manifests/$Version.json"; zip = 'KaidanClub.zip' } | ConvertTo-Json -Compress
[IO.File]::WriteAllText((Join-Path $site 'latest.json.part'), $latest, (New-Object Text.UTF8Encoding($false)))
Move-Item -Force (Join-Path $site 'latest.json.part') (Join-Path $site 'latest.json')
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue

Write-Host ''
Write-Host "已发布 $Version：三个房间都是新版本；玩家下次启动游戏会自动更新。" -ForegroundColor Green
Write-Host ("完整游戏：http://<服务器公网 IP>:7800/KaidanClub.zip（{0:N0} MB）" -f ((Get-Item $zipPath).Length / 1MB)) -ForegroundColor Green
