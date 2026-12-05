@echo off
cd /d "%~dp0"
call build.bat < nul > build.log 2>&1
echo exit code %errorlevel% >> build.log
