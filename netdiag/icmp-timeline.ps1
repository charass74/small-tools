#requires -Version 5.1
<#
  ICMP 黑洞时间线
  用法：
    powershell.exe -NoProfile -File ".\icmp-timeline.ps1"
    powershell.exe -NoProfile -File ".\icmp-timeline.ps1" -Seconds 300

  每輪測一次閘道，每兩輪測一次對外目標。用實際採樣時間標示連續失敗的區間。
  跳過未測的輪次，至少兩次相鄰的實測失敗才列入。ICMP 結果僅反映探測狀態。
#>

param(
    [ValidateRange(1,86400)][int]$Seconds = 180,
    [string]$Target2 = '223.5.5.5',
    [string]$Gateway = ''
)

$ErrorActionPreference = 'Continue'
$outFile = Join-Path $PSScriptRoot ("icmp-timeline-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))

function Resolve-Gateway {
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

function Send-Ping {
    param([string]$Host_, [int]$TimeoutMs = 900)
    $p = New-Object System.Net.NetworkInformation.Ping
    try {
        $r = $p.Send($Host_, $TimeoutMs)
        return ($r.Status -eq [System.Net.NetworkInformation.IPStatus]::Success)
    } catch {
        return $false
    } finally {
        $p.Dispose()
    }
}

function Show-Timeline {
    param([object[]]$Series, [string]$Label, [datetime[]]$Times)

    Write-Host ""
    Write-Host ("  {0}" -f $Label) -ForegroundColor Cyan
    Add-Content -Path $outFile -Value $Label -Encoding UTF8
    for ($i = 0; $i -lt $Series.Count; $i += 60) {
        $t = $Times[$i].ToString('HH:mm:ss')
        $chars = ''
        $end = [math]::Min($i + 59, $Series.Count - 1)
        for ($j = $i; $j -le $end; $j++) {
            if ($null -eq $Series[$j]) { $chars += '.' }
            elseif ($Series[$j]) { $chars += '#' } else { $chars += '_' }
        }
        $line = "  {0}  {1}" -f $t, $chars
        Write-Host $line
        Add-Content -Path $outFile -Value $line -Encoding UTF8
    }
    Write-Host "  （# 通 / _ 丢 / . 未测）"
}

function Get-Blackouts {
    param([object[]]$Series, [datetime[]]$Times, [int]$MinRun = 2)
    $n = 0
    for ($i = 0; $i -le $Series.Count; $i++) {
        if ($i -lt $Series.Count) {
            if ($null -eq $Series[$i]) { continue }
            if (-not $Series[$i]) {
                if ($n -eq 0) { $first = $i }
                $last = $i
                $n++
                continue
            }
        }
        if ($n -ge $MinRun) {
            [pscustomobject]@{
                First = $Times[$first].ToString('HH:mm:ss.fff')
                Last = $Times[$last].ToString('HH:mm:ss.fff')
                Misses = $n
                SpanSec = [Math]::Round(($Times[$last] - $Times[$first]).TotalSeconds, 2)
            }
        }
        $n = 0
    }
}

$gw = Resolve-Gateway
$startTime = Get-Date

Clear-Host
Write-Host ("=" * 78)
Write-Host (" ICMP 黑洞时间线    网关 {0} / 公网 {1} / 採樣 {2} 輪" -f $gw, $Target2, $Seconds)
Write-Host ("=" * 78)
Add-Content -Path $outFile -Value ("网关 {0} / 公网 {1} / 採樣 {2} 輪 / 开始 {3}" -f $gw, $Target2, $Seconds, $startTime) -Encoding UTF8

$gwTimes = New-Object System.Collections.ArrayList
$pubTimes = New-Object System.Collections.ArrayList
$gwSeries  = New-Object System.Collections.ArrayList
$pubSeries = New-Object System.Collections.ArrayList

for ($i = 0; $i -lt $Seconds; $i++) {
    $t0 = Get-Date

    [void]$gwTimes.Add($t0)
    $gwOk = Send-Ping -Host_ $gw
    [void]$gwSeries.Add($gwOk)

    if ($i % 2 -eq 0) {
        [void]$pubTimes.Add((Get-Date))
        $pubOk = Send-Ping -Host_ $Target2
        [void]$pubSeries.Add($pubOk)
    } else {
        [void]$pubTimes.Add($t0)
        [void]$pubSeries.Add($null)
    }

    if (($i % 15) -eq 0) {
        $mark = if ($gwOk) { '通' } else { '丢' }
        Write-Host ("  {0}  已测 {1}/{2}  当前到网关: {3}" -f (Get-Date -Format 'HH:mm:ss'), ($i + 1), $Seconds, $mark)
    }

    $spent = ((Get-Date) - $t0).TotalMilliseconds
    if ($spent -lt 1000) { Start-Sleep -Milliseconds ([int](1000 - $spent)) }
}

Write-Host ""
function Show-Summary {
    param([object[]]$Series, [string]$Label, [datetime[]]$Times)
    Show-Timeline -Series $Series -Label $Label -Times $Times
    $lost = @($Series | Where-Object { $_ -eq $false }).Count
    $tested = @($Series | Where-Object { $null -ne $_ }).Count
    $runs = @(Get-Blackouts -Series $Series -Times $Times)
    $summary = "  探測 {0} 次，未成功 {1} 次，連續失敗（至少 2 次）共 {2} 段" -f $tested, $lost, $runs.Count
    Write-Host $summary -ForegroundColor Yellow
    Add-Content -Path $outFile -Value $summary -Encoding UTF8
    if ($runs.Count -gt 0) {
        $table = $runs | Format-Table -AutoSize First, Last, Misses, SpanSec | Out-String -Width 100
        Write-Host $table
        Add-Content -Path $outFile -Value $table -Encoding UTF8
    }
}

Show-Summary -Series $gwSeries.ToArray() -Label "閘道 $gw" -Times $gwTimes.ToArray()
Show-Summary -Series $pubSeries.ToArray() -Label "對外目標 $Target2" -Times $pubTimes.ToArray()
Write-Host "SpanSec 為首末兩次失敗採樣的間隔，以秒計。"
Write-Host ("結果已存：{0}" -f $outFile)
Read-Host '按回车关闭'
