@echo off
setlocal
cd /d "%~dp0"

if not exist "app\WallpaperDream.exe" (
    call "%~dp0Build_Dev.bat"
    if errorlevel 1 exit /b %errorlevel%
)

start "" "%~dp0app\WallpaperDream.exe" %*
endlocal
