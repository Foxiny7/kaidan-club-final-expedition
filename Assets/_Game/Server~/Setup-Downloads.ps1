# 箱女游戏服务器：下载站（启动时自动更新，用户 2026-12-04 选的方案）。只需运行一次，以管理员身份。

#  1. 打开 Windows 自带的 IIS（只要静态文件）

#  2. 网站“Kaidan Downloads”：C:\HakoDownloads，TCP 7800，整站限速约 6 Mbps（服务器出口 10 Mbps，留给房间）

#  3. 停掉 IIS 默认网站（80 端口），Windows 防火墙放行 TCP 7800

# 阿里云安全组也要放行 TCP 7800（这一步只能在阿里云控制台里做）。

#   C:\HakoDownloads\latest.json            玩家该运行的版本

#   C:\HakoDownloads\manifests\<版本>.json  每个版本由哪些文件、哪些块组成

#   C:\HakoDownloads\chunks\<sha256>.bin    文件块（gzip）

#   C:\HakoDownloads\KaidanClub.zip         完整游戏，给新玩家

$ErrorActionPreference = 'Stop'

$site = 'C:\HakoDownloads'

$siteName = 'Kaidan Downloads'

$port = 7800

$bytesPerSecond = 750000   # 约 6 Mbps

$ruleName = 'Kaidan Downloads (TCP 7800)'



function Say([string]$text) { Write-Host $text -ForegroundColor Cyan }



Say '1/3 打开 IIS'

$feature = Get-WindowsFeature -Name Web-Server

if (-not $feature.Installed) {

    Install-WindowsFeature -Name Web-Server, Web-Static-Content -IncludeManagementTools | Out-Null

}

Import-Module WebAdministration



Say "2/3 网站 $siteName（端口 $port）"

foreach ($folder in @($site, "$site\manifests", "$site\chunks")) {

    New-Item -ItemType Directory -Force -Path $folder | Out-Null

}

# IIS 的匿名访问身份要能读这个文件夹

& icacls $site /grant '*S-1-5-32-568:(OI)(CI)RX' /T /Q | Out-Null

if (Get-Website -Name 'Default Web Site' -ErrorAction SilentlyContinue) {

    Stop-Website -Name 'Default Web Site'

    Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name serverAutoStart -Value $false

}

if (-not (Get-Website -Name $siteName -ErrorAction SilentlyContinue)) {

    New-Website -Name $siteName -PhysicalPath $site -Port $port -IPAddress '*' | Out-Null

}

Set-ItemProperty "IIS:\Sites\$siteName" -Name limits.maxBandwidth -Value $bytesPerSecond

Set-ItemProperty "IIS:\Sites\$siteName" -Name serverAutoStart -Value $true

# .bin / .zip / .json 都要能下载；目录列表保持关闭

foreach ($mime in @(@('.bin', 'application/octet-stream'), @('.json', 'application/json'), @('.zip', 'application/zip'))) {

    $found = Get-WebConfigurationProperty -PSPath "IIS:\Sites\$siteName" -Filter 'system.webServer/staticContent/mimeMap' -Name '.' |

        Where-Object { $_.fileExtension -eq $mime[0] }

    if (-not $found) {

        Add-WebConfigurationProperty -PSPath "IIS:\Sites\$siteName" -Filter 'system.webServer/staticContent' -Name '.' `

            -Value @{ fileExtension = $mime[0]; mimeType = $mime[1] }

    }

}

Set-WebConfigurationProperty -PSPath "IIS:\Sites\$siteName" -Filter 'system.webServer/directoryBrowse' -Name enabled -Value $false

Start-Website -Name $siteName



Say "3/3 Windows 防火墙放行 TCP $port"

if (-not (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)) {

    New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $port -Action Allow -Profile Any | Out-Null

}



$answer = try { (Invoke-WebRequest -UseBasicParsing -Uri "http://127.0.0.1:$port/" -Method Head -TimeoutSec 5).StatusCode } catch { $_.Exception.Response.StatusCode.value__ }

Write-Host ''

Say "下载站已开：http://<服务器公网 IP>:$port/（本机测试应答 $answer；还没有发布版本时 403/404 是正常的）"

Say '提醒：阿里云安全组需要放行 TCP 7800，外面的玩家才能更新。'

