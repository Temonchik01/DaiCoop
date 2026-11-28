@echo off
setlocal enabledelayedexpansion

cd /d "%~dp0..\src\DaiCoop"

set "GAME_DIR=%DAISEN_GAME_DIR%"

if not defined GAME_DIR (
    for %%D in (
        "D:\SteamLibrary\steamapps\common\Daisen"
        "C:\Program Files (x86)\Steam\steamapps\common\Daisen"
        "C:\SteamLibrary\steamapps\common\Daisen"
        "E:\SteamLibrary\steamapps\common\Daisen"
    ) do (
        if not defined GAME_DIR if exist "%%~D\BepInEx\plugins" set "GAME_DIR=%%~D"
    )
)

if not defined GAME_DIR (
    echo Daisen BepInEx plugins directory not found. Set DAISEN_GAME_DIR. 1>&2
    exit /b 1
)

if not exist "%GAME_DIR%\BepInEx\plugins" (
    echo Daisen BepInEx plugins directory not found at "%GAME_DIR%". Set DAISEN_GAME_DIR. 1>&2
    exit /b 1
)

dotnet build -p:GameDir="%GAME_DIR%/"
if errorlevel 1 exit /b %errorlevel%

copy /Y "bin\Debug\net8.0\DaiCoop.dll" "%GAME_DIR%\BepInEx\plugins\DaiCoop.dll" >nul
if errorlevel 1 exit /b %errorlevel%

echo Built and installed DaiCoop.dll to "%GAME_DIR%\BepInEx\plugins\DaiCoop.dll"
endlocal
