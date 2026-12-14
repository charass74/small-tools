@echo off
setlocal
cd /d "%~dp0"
where py >nul 2>nul
if errorlevel 1 goto try_python
py -3 -c "import sys; sys.exit(sys.version_info < (3, 9))" >nul 2>nul
if errorlevel 1 goto try_python
py -3 -E -s -B app\netcheck.py
if errorlevel 1 pause
exit /b
:try_python
where python >nul 2>nul
if errorlevel 1 goto missing
python -c "import sys; sys.exit(sys.version_info < (3, 9))" >nul 2>nul
if errorlevel 1 goto missing
python -E -s -B app\netcheck.py
if errorlevel 1 pause
exit /b
:missing
echo NetScope requires Python 3.9 or newer. Install from https://www.python.org/downloads/windows/ and run this file again.
pause
exit /b 1
