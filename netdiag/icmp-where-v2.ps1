#requires -Version 5.1
<#
  比對 ICMP 的全系統計數器與本次測試結果
  用法：
    powershell.exe -NoProfile -File ".\icmp-where-v2.ps1" -Target 127.0.0.1
    powershell.exe -NoProfile -File ".\icmp-where-v2.ps1" -Target 223.5.5.5 -Count 60

  讀取測試前後的全系統 ICMPv4 統計，包含其他程式的活動。
  請傳入 IPv4 位址。迴圈位址僅供本機測試，測試對外路徑時請另指定目標。
#>

param(
    [ValidateScript({ ([ipaddress]$_).AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork })][string]$Target = '127.0.0.1',
    [ValidateRange(1,86400)][int]$Count = 60
)

$ErrorActionPreference = 'Continue'
$outFile = Join-Path $PSScriptRoot ("icmp-where-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))

function Write-Line {
    param([string]$Text = '', [string]$Color = 'Gray')
    Write-Host $Text -ForegroundColor $Color
    Add-Content -Path $outFile -Value $Text -Encoding UTF8
}

# ---------- 解析：中英文都支持 ----------
function ConvertFrom-IcmpTable {
    param([string[]]$Lines)
    $map = @{}
    foreach ($line in $Lines) {
        if ($line -match '^\s*(\D+?)\s+(\d+)\s+(\d+)\s*$') {
            $label = $matches[1].Trim()
            $map[$label] = [pscustomobject]@{
                Recv = [int64]$matches[2]
                Sent = [int64]$matches[3]
            }
        }
    }
    return $map
}

function Get-StatValue {
    param($Map, [string[]]$Aliases, [string]$Field)
    foreach ($a in $Aliases) {
        if ($Map.ContainsKey($a)) { return $Map[$a].$Field }
    }
    return $null
}

$aliasEcho   = @('Echos', '回显', '回顯')
$aliasReply  = @('Echo Replies', '回显回复', '回顯回覆')
$aliasMsg    = @('Messages', '消息', '訊息')

# ---------- 发送 ----------
function Send-OnePing {
    param([string]$Host_)
    $p = New-Object System.Net.NetworkInformation.Ping
    try {
        $r = $p.Send($Host_, 900)
        return ($r.Status -eq [System.Net.NetworkInformation.IPStatus]::Success)
    } catch { return $false } finally { $p.Dispose() }
}

Write-Line ("=" * 80) 'Cyan'
Write-Line (" ICMP 計數器對照 v2    目标 {0}    次数 {1}" -f $Target, $Count) 'Cyan'
Write-Line ("=" * 80) 'Cyan'

$rawBefore = @(netstat -s -p icmp)
$before = ConvertFrom-IcmpTable -Lines $rawBefore
$e0 = Get-StatValue -Map $before -Aliases $aliasEcho  -Field 'Sent'
$r0 = Get-StatValue -Map $before -Aliases $aliasReply -Field 'Recv'

Write-Line ""
Write-Line "发送前的原始统计表：" 'DarkGray'
$rawBefore | ForEach-Object { Write-Line ("    " + $_) 'DarkGray' }

if ($null -eq $e0 -or $null -eq $r0) {
    Write-Line ""
    Write-Line " 缺少回顯或回顯回覆欄位，請檢查系統語言及上方統計表。" 'Red'
    Write-Line ""
    Read-Host '按回车关闭'
    exit 1
}

Write-Line ""
Write-Line ("基线：回显 已发送 = {0}    回显回复 已接收 = {1}" -f $e0, $r0) 'Yellow'

$success = 0
$series = New-Object System.Collections.ArrayList
Write-Line ""
for ($i = 0; $i -lt $Count; $i++) {
    $t0 = Get-Date
    $ok = Send-OnePing -Host_ $Target
    if ($ok) { $success++ }
    [void]$series.Add($ok)

    if (($i % 10) -eq 9) {
        $chunk = ($series[($i - 9)..$i] | ForEach-Object { if ($_) { '#' } else { '_' } }) -join ''
        Write-Line ("  {0}  [{1}/{2}] {3}" -f (Get-Date -Format 'HH:mm:ss'), ($i + 1), $Count, $chunk)
    }

    $spent = ((Get-Date) - $t0).TotalMilliseconds
    if ($spent -lt 1000) { Start-Sleep -Milliseconds ([int](1000 - $spent)) }
}

$rawAfter = @(netstat -s -p icmp)
$after = ConvertFrom-IcmpTable -Lines $rawAfter
$e1 = Get-StatValue -Map $after -Aliases $aliasEcho  -Field 'Sent'
$r1 = Get-StatValue -Map $after -Aliases $aliasReply -Field 'Recv'

if ($null -eq $e1 -or $null -eq $r1 -or $e1 -lt $e0 -or $r1 -lt $r0) {
    Write-Line "統計欄位遺失或已重設，請重新測量。" 'Red'
    exit 1
}
$dEcho = $e1 - $e0
$dRepl = $r1 - $r0
$loss = [math]::Round(100 * ($Count - $success) / $Count, 1)

$maxRun = 0; $run = 0
foreach ($s in $series) { if ($s) { $run = 0 } else { $run++; if ($run -gt $maxRun) { $maxRun = $run } } }

Write-Line ""
Write-Line ("=" * 80) 'Cyan'
Write-Line " 结果" 'Cyan'
Write-Line ("=" * 80) 'Cyan'
Write-Line ("  ping 尝试            : {0}" -f $Count)
Write-Line ("  ping 成功            : {0}" -f $success)
Write-Line ("  探測未成功          : {0}%    最長連續未成功 {1} 次" -f $loss, $maxRun) 'Yellow'
Write-Line ("  系統回顯發送增量    : {0}" -f $dEcho)
Write-Line ("  系統回顯回覆接收增量: {0}" -f $dRepl)
Write-Line " 系統統計包含其他程序的 ICMP 活動，僅供對照。"
if ($loss -gt 0) {
    Write-Line " 可另測閘道與其他目標，比較回覆率。逾時、限速或目標停用回覆都會影響結果。"
}
Write-Line ""
Write-Line "发送后的原始统计表：" 'DarkGray'
$rawAfter | ForEach-Object { Write-Line ("    " + $_) 'DarkGray' }

Write-Line ""
Write-Line ("结果已存：{0}" -f $outFile)
Write-Line ""
Read-Host '按回车关闭'
