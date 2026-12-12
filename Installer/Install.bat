@echo off
setlocal
title Stardew Assist installer
if not exist "%~dp0files\setup.ps1" goto missing
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\setup.ps1" %*
set code=%ERRORLEVEL%
echo.
pause
exit /b %code%

:missing
echo The installer's files are missing. If you opened the zip, unzip it first,
echo then run Install.bat from the unzipped folder.
echo.
pause
exit /b 1
