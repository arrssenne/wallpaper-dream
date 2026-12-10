@echo off
setlocal
cd /d "%~dp0"

echo [Wallpaper Dream] Compilation legere (.NET 9 local) vers .\app\ ...
dotnet publish "src\WallpaperDream.App\WallpaperDream.App.csproj" -c Release -r win-x64 --self-contained false -o "app"
if errorlevel 1 exit /b %errorlevel%

dotnet publish "src\WallpaperDream.Cli\WallpaperDream.Cli.csproj" -c Release -r win-x64 --self-contained false -o "app"
if errorlevel 1 exit /b %errorlevel%

echo.
echo Termine : .\app\WallpaperDream.exe et .\app\wallctl.exe sont prets.
endlocal
