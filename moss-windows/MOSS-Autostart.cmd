@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not defined MOSS_ROOT set "MOSS_ROOT=%~dp0."
set "MOSS_PYTHON=%MOSS_ROOT%\venv\Scripts\python.exe"
set "MOSS_API=%MOSS_ROOT%\moss_openai_api.py"
set "MOSS_STARTUP=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup"

rem Point Windows straight at the local Python service. The installer can be moved later.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference = 'Stop';" ^
  "foreach ($file in @($env:MOSS_PYTHON, $env:MOSS_API)) { if (-not [IO.File]::Exists($file)) { throw ('Missing file: ' + $file) } };" ^
  "$folder = [IO.Directory]::CreateDirectory($env:MOSS_STARTUP);" ^
  "$path = Join-Path $folder.FullName 'MOSS-Image-Cherry.lnk';" ^
  "$shell = New-Object -ComObject WScript.Shell;" ^
  "$arguments = '-X utf8 ' + [char]34 + $env:MOSS_API + [char]34 + ' --port 8190 --comfy 127.0.0.1:8189';" ^
  "$link = $shell.CreateShortcut($path);" ^
  "$link.TargetPath = $env:MOSS_PYTHON;" ^
  "$link.Arguments = $arguments;" ^
  "$link.WorkingDirectory = $env:MOSS_ROOT;" ^
  "$link.WindowStyle = 7;" ^
  "$link.Description = 'MOSS image generation for Cherry Studio';" ^
  "$link.Save();" ^
  "$saved = $shell.CreateShortcut($path);" ^
  "if (-not [IO.File]::Exists($path) -or $saved.TargetPath -ne $env:MOSS_PYTHON -or $saved.Arguments -cne $arguments -or $saved.WorkingDirectory -ne $env:MOSS_ROOT -or $saved.WindowStyle -ne 7) { throw 'Could not verify the Windows startup shortcut.' }"
if errorlevel 1 goto failed

echo [OK] MOSS will start automatically when you sign in to Windows.
echo Cherry Studio API: http://127.0.0.1:8190/v1
timeout /t 5 /nobreak >nul 2>&1
exit /b 0

:failed
echo [ERROR] Could not enable MOSS auto-start. See the message above.
pause
exit /b 1
