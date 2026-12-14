#requires -Version 5.1
<#
  网络丢包对比检测 v2
  用法：
    powershell.exe -NoProfile -File ".\net-loss-test-v2.ps1"
  可选：
    -Pings 100 -TcpProbes 40 -DnsProbes 50 -LanPeer 192.168.1.50

  比較 ICMP 未回覆、TCP 連線失敗與系統 DNS 查詢錯誤。
  可指定 -Gateway，另外可用 -LanPeer 測試自己管理的區域網路設備。
#>

param(
    [ValidateRange(1,86400)][int]$Pings = 100,
    [ValidateRange(1,86400)][int]$TcpProbes = 40,
    [ValidateRange(1,86400)][int]$DnsProbes = 50,
    [string]$LanPeer = '',
    [string]$Gateway = ''
)

$ErrorActionPreference = 'Continue'
$resultFile = Join-Path $PSScriptRoot ("result-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))

function Write-Line {
    param([string]$Text = '')
    Write-Host $Text
    Add-Content -Path $resultFile -Value $Text -Encoding UTF8
}

function Get-Gateway {
    if ($Gateway) { return $Gateway }
    try {
        $g = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction Stop |
              Sort-Object RouteMetric | Select-Object -First 1).NextHop
        if ($g -and $g -ne '0.0.0.0') { return $g }
    } catch { }
    $line = route print -4 | Select-String '^\s+0\.0\.0\.0\s+0\.0\.0\.0\s+' | Select-Object -First 1
    if ($line) {
        $nextHop = ($line.ToString().Trim() -split '\s+')[2]
        if ($nextHop -match '^\d+\.\d+\.\d+\.\d+$' -and $nextHop -ne '0.0.0.0') { return $nextHop }
    }
    throw '找不到預設閘道，請指定 -Gateway。'
}

function Test-IcmpTarget {
    param([string]$Target, [int]$Count)

    $raw = & ping.exe -n $Count -w 1000 $Target 2>&1
    $recv = @($raw | Where-Object { $_ -match 'ttl=' }).Count
    $loss = if ($Count -gt 0) { [math]::Round(100 * ($Count - $recv) / $Count, 1) } else { 0 }

    $rtts = @()
    foreach ($l in $raw) { if ($l -match 'ttl=' -and $l -match '[=<]\s*(\d+)\s*ms') { $rtts += [int]$matches[1] } }

    $maxRun = 0; $run = 0
    foreach ($l in $raw) {
        if ($l -match 'ttl=') { $run = 0 }
        elseif ($l -match '超时|逾時|timed out|无法访问|無法連線|unreachable') { $run++; if ($run -gt $maxRun) { $maxRun = $run } }
    }

    $min = $avg = $max = 0
    if ($rtts.Count -gt 0) {
        $m = $rtts | Measure-Object -Average -Minimum -Maximum
        $min = [int]$m.Minimum; $avg = [math]::Round($m.Average, 1); $max = [int]$m.Maximum
    }

    [pscustomobject]@{
        Target = $Target; Sent = $Count; Recv = $recv; LossPct = $loss
        Min = $min; Avg = $avg; Max = $max; Blackout = $maxRun
    }
}

function Test-TcpTarget {
    param([string]$Target, [int]$Port, [int]$Count, [int]$TimeoutMs = 2000)

    $rtts = @(); $fail = 0
    for ($i = 0; $i -lt $Count; $i++) {
        $c = New-Object System.Net.Sockets.TcpClient
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            if ($c.ConnectAsync($Target, $Port).Wait($TimeoutMs)) {
                $sw.Stop(); $rtts += $sw.Elapsed.TotalMilliseconds
            } else { $fail++ }
        } catch { $fail++ } finally { $c.Dispose() }
        Start-Sleep -Milliseconds 120
    }

    $loss = if ($Count -gt 0) { [math]::Round(100 * $fail / $Count, 1) } else { 0 }
    $min = $avg = $max = 0
    if ($rtts.Count -gt 0) {
        $m = $rtts | Measure-Object -Average -Minimum -Maximum
        $min = [math]::Round($m.Minimum, 1); $avg = [math]::Round($m.Average, 1); $max = [math]::Round($m.Maximum, 1)
    }

    [pscustomobject]@{
        Target = "${Target}:$Port"; Sent = $Count; Recv = ($Count - $fail); LossPct = $loss
        Min = $min; Avg = $avg; Max = $max; Blackout = 0
    }
}

function Test-DnsTarget {
    param([int]$Count)

    $ok = 0; $fail = 0; $rtts = @()
    for ($i = 0; $i -lt $Count; $i++) {
        $name = 'probe{0}.{1}.example' -f $i, ([guid]::NewGuid().ToString('N').Substring(0, 6))
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $null = [System.Net.Dns]::GetHostAddresses($name)
            $sw.Stop(); $ok++; $rtts += $sw.Elapsed.TotalMilliseconds
        } catch [System.Net.Sockets.SocketException] {
            $sw.Stop()
            if ($_.Exception.SocketErrorCode -notin @('HostNotFound','NoData')) { $fail++ }
            else { $ok++; $rtts += $sw.Elapsed.TotalMilliseconds }   # NXDOMAIN 也是服务器正常回应
        } catch { $sw.Stop(); $fail++ }
        Start-Sleep -Milliseconds 150
    }

    $loss = if ($Count -gt 0) { [math]::Round(100 * $fail / $Count, 1) } else { 0 }
    $min = $avg = $max = 0
    if ($rtts.Count -gt 0) {
        $m = $rtts | Measure-Object -Average -Minimum -Maximum
        $min = [math]::Round($m.Minimum, 1); $avg = [math]::Round($m.Average, 1); $max = [math]::Round($m.Maximum, 1)
    }

    [pscustomobject]@{
        Target = '系統 DNS'; Sent = $Count; Recv = ($Count - $fail); LossPct = $loss
        Min = $min; Avg = $avg; Max = $max; Blackout = 0
    }
}

Write-Line ("=" * 80)
Write-Line (" 网络丢包对比检测 v2    开始时间 {0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
Write-Line ("=" * 80)

$gw = Get-Gateway
Write-Line ""
Write-Line ("默认网关：{0}" -f $gw)
Write-Line ("步骤 1/3：ICMP（每目标 {0} 包）" -f $Pings)
$icmpGw  = Test-IcmpTarget -Target $gw          -Count $Pings
$icmpPub = Test-IcmpTarget -Target '223.5.5.5'  -Count $Pings

Write-Line ("步骤 2/3：TCP（公网两台主机 + 路由器管理口参考）")
$tcpA = Test-TcpTarget -Target '223.5.5.5'  -Port 443 -Count $TcpProbes
$tcpB = Test-TcpTarget -Target '119.29.29.29' -Port 443 -Count $TcpProbes
$tcpRef = Test-TcpTarget -Target $gw -Port 80 -Count $TcpProbes

$tcpLan = $null
if ($LanPeer) {
    Write-Line ("附加：局域网对端 {0}" -f $LanPeer)
    $tcpLan = Test-TcpTarget -Target $LanPeer -Port 445 -Count $TcpProbes
}

Write-Line ("步骤 3/3：系統 DNS（{0} 次查詢）" -f $DnsProbes)
$udp = Test-DnsTarget -Count $DnsProbes

Write-Line ""
Write-Line ("=" * 80)
Write-Line " 测试结果"
Write-Line ("=" * 80)

$main = @($icmpGw, $icmpPub, $tcpA, $tcpB, $udp)
$main | Format-Table -AutoSize Target, Sent, Recv, LossPct, Min, Avg, Max, Blackout |
    Out-String -Width 130 | ForEach-Object { Write-Line $_ }

Write-Line " —— 以下仅供参考，不计入结论 ——"
@($tcpRef) + $(if ($tcpLan) { @($tcpLan) } else { @() }) |
    Format-Table -AutoSize Target, Sent, Recv, LossPct, Min, Avg, Max |
    Out-String -Width 130 | ForEach-Object { Write-Line $_ }

Write-Line ""
Write-Line " 讀表提示"
Write-Line " LossPct 表示本次各類探測的失敗比例。Min、Avg、Max 為已取得的耗時（毫秒），沒有樣本時顯示 0。"
Write-Line " ICMP 的 Blackout 表示連續逾時或無法到達的次數。個別目標可能限制回覆。"
Write-Line " TCP 測試包含連線建立時間，關閉的服務、拒絕連線或逾時都可能造成失敗。"
Write-Line " 系統 DNS 查詢把名稱不存在視為有效回應。快取、解析策略及上游協定都可能影響結果。"
Write-Line " 請對照其他時段、網路和裝置的結果，再判斷問題來源。"
Write-Line ""
Write-Line ("报告已保存：{0}" -f $resultFile)
Write-Line ""
Read-Host '按回车关闭'
