param([string]$Installer = (Join-Path $PSScriptRoot '..\release\NetScope-1.4.0-Windows-Setup.exe'))
$ErrorActionPreference = 'Stop'
$setup = (Resolve-Path $Installer).Path
$product = '{AE5F979A-0CBF-4C21-9E05-F1643B5247AB}'
$app = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\NetScope\NetScope.exe'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'NetScope.lnk'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'NetScope.lnk'
$wsh = New-Object -ComObject WScript.Shell
if ((Test-Path $app) -or (Test-Path $desktop) -or (Test-Path $start)) {
    throw 'Use a clean Windows test user. NetScope files already exist.'
}
function Install-Client {
    $proc = Start-Process -FilePath $setup -ArgumentList '--quiet' -Wait -PassThru
    if ($proc.ExitCode -notin @(0,3010)) { throw "Installation failed ($($proc.ExitCode))." }
}
function Check-Links {
    foreach ($link in @($desktop,$start)) {
        if (-not (Test-Path -LiteralPath $link)) { throw "Missing shortcut: $link" }
        $resolved = $wsh.CreateShortcut($link)
        if ($resolved.TargetPath -ne $app) { throw "Wrong shortcut target: $($resolved.TargetPath)" }
        if ($resolved.WorkingDirectory -ne (Split-Path $app)) { throw 'Wrong shortcut working directory.' }
    }
}
$installed = $false
try {
    Install-Client
    $installed = $true
    if (-not (Test-Path -LiteralPath $app)) { throw 'Application was not installed.' }
    Check-Links
    $client = Start-Process -FilePath $desktop -PassThru
    try {
        if (-not $client.WaitForInputIdle(15000)) { throw 'Application input did not become ready.' }
        $limit = [DateTime]::UtcNow.AddSeconds(10)
        do { $client.Refresh(); if ($client.MainWindowHandle -ne 0) { break }; Start-Sleep -Milliseconds 200 } while ([DateTime]::UtcNow -lt $limit)
        if ($client.MainWindowHandle -eq 0) { throw 'Native window handle missing.' }
    } finally {
        if ($client -and -not $client.HasExited) {
            [void]$client.CloseMainWindow()
            if (-not $client.WaitForExit(5000)) { $client.Kill() }
        }
    }
    Remove-Item -LiteralPath $desktop
    Install-Client
    Check-Links
} finally {
    if ($installed) {
        $p = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\msiexec.exe') -ArgumentList @('/x',$product,'/qn','/norestart') -Wait -PassThru
        if ($p.ExitCode -notin @(0,3010)) { throw "Uninstall failed ($($p.ExitCode))." }
    }
}
if ((Test-Path $app) -or (Test-Path $desktop) -or (Test-Path $start)) { throw 'Uninstall left the application or a shortcut.' }
Write-Host 'Passed: install, both shell links, native window, repair, uninstall.'
