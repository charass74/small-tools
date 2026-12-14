#requires -Version 5.1
<#
  抓游戏的真实连接
  用法：打游戏的时候，另开一个窗口跑
    powershell.exe -NoProfile -File ".\game-conn.ps1"
    powershell.exe -NoProfile -File ".\game-conn.ps1" -Seconds 90

  每輪列出本機各程序的遠端端點，依通訊協定、遠端位址與 PID 彙總。
  僅保留 netstat 顯示遠端位址的連線，UDP 常僅顯示 *:*，因此會被略過。
  結果涵蓋各程序，請先檢查內容再分享。
#>

param(
    [ValidateRange(1,86400)][int]$Seconds = 60
)

$ErrorActionPreference = 'Continue'
$outFile = Join-Path $PSScriptRoot ("game-conn-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))

$hits = @{}
$pidNames = @{}

function Resolve-PidName {
    param([string]$Pid_)
    if ($script:pidNames.ContainsKey($Pid_)) { return $script:pidNames[$Pid_] }
    $name = ''
    try {
        $p = Get-Process -Id ([int]$Pid_) -ErrorAction Stop
        $name = $p.ProcessName
        if ($p.Path) { $name = "{0} | {1}" -f $name, (Split-Path $p.Path -Leaf) }
    } catch { $name = "(读不到)" }
    $script:pidNames[$Pid_] = $name
    return $name
}

Write-Host ("=" * 78) -ForegroundColor Cyan
Write-Host (" 抓连接    採樣 {0} 輪    开始 {1}" -f $Seconds, (Get-Date -Format 'HH:mm:ss')) -ForegroundColor Cyan
Write-Host ("=" * 78) -ForegroundColor Cyan
Write-Host " 现在去开一局游戏，让它跑起来。" -ForegroundColor Yellow

for ($i = 0; $i -lt $Seconds; $i++) {
    $lines = @(netstat -ano -p udp 2>$null) + @(netstat -ano -p tcp 2>$null | Select-String 'ESTABLISHED')
    foreach ($line in $lines) {
        $s = $line.ToString()
        if ($s -match '^\s*(UDP|TCP)\s+(\S+)\s+(\S+)\s*(ESTABLISHED)?\s+(\d+)\s*$') {
            $proto = $matches[1]
            $remote = $matches[3]
            $pidv = $matches[5]
            if ($remote -match '^\*:\*$' -or $remote -eq '') { continue }
            if ($remote -match '^0\.0\.0\.0') { continue }
            # 跳过本机回环
            if ($remote -match '^(127\.|\[::1\])') { continue }
            $key = "{0}|{1}|{2}" -f $proto, $remote, $pidv
            if (-not $hits.ContainsKey($key)) {
                $hits[$key] = @{ Proto = $proto; Remote = $remote; Pid = $pidv; Hits = 0 }
            }
            $hits[$key].Hits++
        }
    }

    if (($i % 10) -eq 9) {
        Write-Host ("  {0}  已采样 {1}/{2}  记到 {3} 个端点" -f (Get-Date -Format 'HH:mm:ss'), ($i + 1), $Seconds, $hits.Count)
    }
    Start-Sleep -Seconds 1
}

Write-Host ""
Write-Host ("=" * 78) -ForegroundColor Cyan
Write-Host " 结果" -ForegroundColor Cyan
Write-Host ("=" * 78) -ForegroundColor Cyan

if ($hits.Count -eq 0) {
    Write-Host " 一个端点都没抓到。可能采样时游戏没在跑，或者游戏用的是未连接的 UDP socket。" -ForegroundColor Yellow
} else {
    $rows = foreach ($k in $hits.Keys) {
        $h = $hits[$k]
        [pscustomobject]@{
            协议   = $h.Proto
            远端   = $h.Remote
            进程ID = $h.Pid
            进程   = (Resolve-PidName -Pid_ $h.Pid)
            出现次数 = $h.Hits
        }
    }
    $rows | Sort-Object -Property 出现次数 -Descending |
        Format-Table -AutoSize 协议, 远端, 进程ID, 进程, 出现次数 |
        Out-String -Width 160 | ForEach-Object {
            Write-Host $_
            Add-Content -Path $outFile -Value $_ -Encoding UTF8
        }

    Write-Host ""
    Write-Host " 判读提示：" -ForegroundColor Yellow
    Write-Host "   - 請先按程序名稱與 PID 找到遊戲，再核對遠端位址。"
    Write-Host "   - 出現次數表示觀察到該連線的採樣次數，無法單獨判定流量、地區或中轉情況。"
}

Write-Host ""
if (Test-Path -LiteralPath $outFile) { Write-Host (" 結果已存：{0}" -f $outFile) }
Write-Host ""
Read-Host '按回车关闭'
