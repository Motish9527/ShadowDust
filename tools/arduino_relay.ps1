# 影子之名：Arduino 中繼
# Arduino（Mega 2560）用 USB 接在這台電腦上，這個程式把序列埠轉成 UDP，讓頭盔（或編輯器）裡的遊戲收發。
#   Arduino → 遊戲：每一行原文轉送到遊戲的 UDP 5071
#   遊戲 → Arduino：遊戲送 "CMD:b" 到這台電腦的 UDP 5072，這裡把 b 寫進序列埠
#   遊戲每秒送 "HELLO"，這裡就知道頭盔的 IP；這裡每秒也廣播 "RELAY:..."，讓頭盔找到這台電腦
# 視窗裡可以直接打指令再按 Enter 送給 Arduino（例如 b、e、q、?、A91），跟 Arduino IDE 的序列埠視窗一樣。
# Ctrl+C 結束時會先送 e（全部解除）。
param(
    [string]$Port = "",
    [int]$Baud = 115200
)

$GamePort = 5071
$RelayPort = 5072
$ErrorActionPreference = "Stop"

function Find-ArduinoPort {
    # 藍牙的虛擬序列埠不是 Arduino，開它還可能卡住，先排除
    $devices = @()
    try { $devices = @(Get-CimInstance Win32_PnPEntity | Where-Object { $_.Name -match "\((COM\d+)\)" }) } catch { }
    $bluetooth = @($devices | Where-Object { $_.Name -match "藍牙|Bluetooth" } | ForEach-Object { if ($_.Name -match "\((COM\d+)\)") { $Matches[1] } })
    $names = @([System.IO.Ports.SerialPort]::GetPortNames() | Sort-Object -Unique | Where-Object { $bluetooth -notcontains $_ })
    $hit = $devices | Where-Object { $_.Name -match "Arduino|Mega|CH340|USB.?Serial" } | Select-Object -First 1
    if ($hit -and $hit.Name -match "\((COM\d+)\)") { return $Matches[1] }
    if ($names.Count -eq 0) { return $null }   # 還沒插上，2 秒後再找
    if ($names.Count -eq 1) { return $names[0] }
    Write-Host "找到好幾個序列埠：$($names -join ', ')" -ForegroundColor Yellow
    return Read-Host "輸入 Arduino 的序列埠（例如 COM5）"
}

function Open-Serial {
    param([string]$Name)
    $sp = New-Object System.IO.Ports.SerialPort $Name, $Baud, "None", 8, "One"
    $sp.NewLine = "`n"
    $sp.Encoding = [System.Text.Encoding]::UTF8
    $sp.DtrEnable = $true   # Mega 會重開機，開機後印 EVENT:READY
    $sp.ReadTimeout = 50
    $sp.Open()
    return $sp
}

$udp = New-Object System.Net.Sockets.UdpClient $RelayPort
$udp.EnableBroadcast = $true
# Windows：送到沒人在聽的遊戲後，下一次 Receive 會丟「連線被強制關閉」。關掉這個行為（SIO_UDP_CONNRESET）
try { [void]$udp.Client.IOControl(-1744830452, [byte[]](0, 0, 0, 0), $null) } catch { }
$broadcast = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Broadcast), $GamePort
$clients = @{}          # 遊戲的 IP → 最後一次收到 HELLO 的時間
$serial = $null
$serialName = $Port
$nextOpen = [DateTime]::MinValue
$nextBeacon = [DateTime]::MinValue
$lineBuffer = ""
$typed = ""
$lastStatus = ""

function Send-Game {
    param([string]$Text, $Target)
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text)
    try { [void]$udp.Send($bytes, $bytes.Length, $Target) } catch { }
}

function Send-AllGames {
    param([string]$Text)
    $now = Get-Date
    foreach ($ip in @($clients.Keys)) {
        if (($now - $clients[$ip]).TotalSeconds -gt 5) {
            Write-Host "[中繼] 遊戲 $ip 離開了" -ForegroundColor DarkGray
            $clients.Remove($ip)
            continue
        }
        Send-Game $Text (New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Parse($ip)), $GamePort)
    }
}

function Write-Arduino {
    param([string]$Text, [string]$From)
    if ($null -eq $serial -or -not $serial.IsOpen) {
        Write-Host "[中繼] Arduino 沒接上，$From 的指令 $Text 沒送出" -ForegroundColor Yellow
        return
    }
    try {
        $serial.Write($Text)
        # 充氣校準每 0.1 秒送的 c、第三關持續充氣每 0.5 秒送的 a，不印
        if ($Text -cne 'c' -and $Text -cne 'a') { Write-Host "[$From → Arduino] $Text" -ForegroundColor Cyan }
    } catch {
        Write-Host "[中繼] 寫入序列埠失敗：$($_.Exception.Message)" -ForegroundColor Red
    }
}

Write-Host "影子之名 Arduino 中繼：遊戲收 UDP $GamePort，這裡收 UDP $RelayPort" -ForegroundColor Green
$ips = [System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName()) | Where-Object { $_.AddressFamily -eq "InterNetwork" }
Write-Host "這台電腦的 IP：$($ips -join ', ')（頭盔要連同一個 Wi-Fi）"
Write-Host "在這裡打指令再按 Enter 可以直接送給 Arduino，Ctrl+C 結束"

try {
    while ($true) {
        $now = Get-Date

        # ---- 序列埠：沒開就每 2 秒試一次 ----
        if (($null -eq $serial -or -not $serial.IsOpen) -and $now -ge $nextOpen) {
            $nextOpen = $now.AddSeconds(2)
            if ([string]::IsNullOrEmpty($serialName)) { $serialName = Find-ArduinoPort }
            if (-not [string]::IsNullOrEmpty($serialName)) {
                try {
                    $serial = Open-Serial $serialName
                    Write-Host "[中繼] 已連上 Arduino（$serialName，$Baud）" -ForegroundColor Green
                } catch {
                    Write-Host "[中繼] 開不了 $serialName：$($_.Exception.Message)（Arduino IDE 的序列埠視窗要先關掉）" -ForegroundColor Yellow
                    $serial = $null
                    if ([string]::IsNullOrEmpty($Port)) { $serialName = "" }
                }
            }
        }

        # ---- Arduino → 遊戲 ----
        if ($null -ne $serial -and $serial.IsOpen) {
            try {
                if ($serial.BytesToRead -gt 0) { $lineBuffer += $serial.ReadExisting() }
            } catch {
                Write-Host "[中繼] Arduino 斷線了：$($_.Exception.Message)" -ForegroundColor Red
                try { $serial.Close() } catch { }
                $serial = $null
            }
            while ($lineBuffer.Contains("`n")) {
                $i = $lineBuffer.IndexOf("`n")
                $line = $lineBuffer.Substring(0, $i).Trim()
                $lineBuffer = $lineBuffer.Substring($i + 1)
                if ($line.Length -eq 0) { continue }
                Send-AllGames $line
                if ($line.StartsWith("SL:")) {
                    if ($line -ne $lastStatus) { $Host.UI.RawUI.WindowTitle = "Arduino 中繼 — $line — 遊戲 $($clients.Count) 個"; $lastStatus = $line }
                } else {
                    Write-Host "[Arduino] $line" -ForegroundColor White
                }
            }
        }

        # ---- 遊戲 → Arduino ----
        while ($udp.Available -gt 0) {
            $from = New-Object System.Net.IPEndPoint ([System.Net.IPAddress]::Any), 0
            try { $data = $udp.Receive([ref]$from) } catch { continue }
            $text = [System.Text.Encoding]::UTF8.GetString($data).Trim()
            $ip = $from.Address.ToString()
            if (-not $clients.ContainsKey($ip)) { Write-Host "[中繼] 遊戲 $ip 連上了" -ForegroundColor Green }
            $clients[$ip] = $now
            if ($text.StartsWith("CMD:")) { Write-Arduino $text.Substring(4) "遊戲 $ip" }
        }

        # ---- 每秒：讓遊戲知道這台電腦在哪、Arduino 有沒有接上 ----
        if ($now -ge $nextBeacon) {
            $nextBeacon = $now.AddSeconds(1)
            $state = if ($null -ne $serial -and $serial.IsOpen) { "RELAY:OK" } else { "RELAY:NOARDUINO" }
            Send-Game $state $broadcast
            Send-AllGames $state
        }

        # ---- 鍵盤：打字再按 Enter 送給 Arduino ----
        $hasKey = $false
        try { $hasKey = [Console]::KeyAvailable } catch { }   # 沒有主控台（例如被別的程式啟動）時不能讀鍵盤
        while ($hasKey) {
            $key = [Console]::ReadKey($true)
            if ($key.Key -eq "Enter") {
                if ($typed.Length -gt 0) { Write-Host ""; Write-Arduino $typed "鍵盤" }
                $typed = ""
            } elseif ($key.Key -eq "Backspace") {
                if ($typed.Length -gt 0) { $typed = $typed.Substring(0, $typed.Length - 1); Write-Host "`b `b" -NoNewline }
            } elseif ($key.KeyChar -ne [char]0) {
                $typed += $key.KeyChar
                Write-Host $key.KeyChar -NoNewline
            }
            $hasKey = [Console]::KeyAvailable
        }

        Start-Sleep -Milliseconds 5
    }
} finally {
    if ($null -ne $serial -and $serial.IsOpen) {
        try { $serial.Write("e"); Start-Sleep -Milliseconds 100; $serial.Close() } catch { }
        Write-Host "[中繼] 已送 e（全部解除）並關閉序列埠"
    }
    $udp.Close()
}
