@echo off
cd /d "%~dp0"
setlocal
if exist "%~dp0portable\python\pythonw.exe" (
    set "PYTHONHOME=%~dp0portable\python"
    "%~dp0portable\python\pythonw.exe" "%~dp0tools\catchup_settings.py"
) else (
    pythonw.exe "%~dp0tools\catchup_settings.py"
)
