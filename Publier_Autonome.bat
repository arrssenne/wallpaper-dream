@echo off
setlocal
cd /d "%~dp0"

echo [Wallpaper Dream] Publication autonome (SingleFile + SelfContained win-x64) vers .\dist\ ...
if exist "dist" rmdir /s /q "dist"

dotnet publish "src\WallpaperDream.App\WallpaperDream.App.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -p:EnableCompressionInSingleFile=true -o "dist"
if errorlevel 1 exit /b %errorlevel%

dotnet publish "src\WallpaperDream.Cli\WallpaperDream.Cli.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -p:EnableCompressionInSingleFile=true -o "dist"
if errorlevel 1 exit /b %errorlevel%

if exist "dist\*.pdb" del /q "dist\*.pdb"

(
echo Wallpaper Dream - Edition autonome Windows (x64^)
echo Made by Arrssenne
echo.
echo 1. Lance WallpaperDream.exe ^(aucune installation .NET requise^).
echo 2. Cliquer sur (X^) masque l'application dans la zone de notification ^(System Tray^).
echo 3. Clic droit sur l'icone du System Tray ^> Quitter pour fermer completement.
echo 4. Utilise wallctl.exe pour piloter l'application depuis un Stream Deck.
) > "dist\LISEZ-MOI.txt"

echo.
echo Publication autonome terminee dans .\dist\
dir /b "dist"
endlocal
