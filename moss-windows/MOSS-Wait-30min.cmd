@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not defined MOSS_ROOT set "MOSS_ROOT=%~dp0."
set "MOSS_BRIDGE=%MOSS_ROOT%\moss_openai_api.py"

rem The model, prompt, resolution and sampling steps are independent of this wait.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference = 'Stop';" ^
  "$path = $env:MOSS_BRIDGE;" ^
  "$oneByte = [Text.Encoding]::GetEncoding(28591);" ^
  "$source = $oneByte.GetString([IO.File]::ReadAllBytes($path));" ^
  "$rule = [regex]'(?m)^    return run_graph\(graph, timeout=(900|1800)\)(?=\r?$)';" ^
  "$hits = $rule.Matches($source);" ^
  "if ($hits.Count -ne 1) { throw 'Unexpected MOSS bridge version. Patch cancelled.' };" ^
  "$seconds = $hits[0].Groups[1];" ^
  "if ($seconds.Value -eq '1800') { exit 0 };" ^
  "$updated = $source.Remove($seconds.Index, $seconds.Length).Insert($seconds.Index, '1800');" ^
  "$tag = [guid]::NewGuid().ToString('N');" ^
  "$temp = $path + '.' + $tag + '.tmp';" ^
  "$backup = $path + '.before-wait-' + $tag + '.bak';" ^
  "try {" ^
  "    [IO.File]::WriteAllBytes($temp, $oneByte.GetBytes($updated));" ^
  "    if (-not [string]::Equals($source, $oneByte.GetString([IO.File]::ReadAllBytes($path)), [StringComparison]::Ordinal)) { throw 'The bridge changed during this operation. Please try again.' };" ^
  "    [IO.File]::Replace($temp, $path, $backup);" ^
  "    Write-Host ('Backup: ' + $backup);" ^
  "} finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }"
if errorlevel 1 goto failed

echo [OK] Text-to-image wait: 30 minutes. Applies the next time MOSS starts.
timeout /t 5 /nobreak >nul 2>&1
exit /b 0

:failed
echo [ERROR] Could not apply the timeout change. See the message above.
pause
exit /b 1
