@echo off
setlocal
set BUILD_DIR=%~dp0build
if not exist "%BUILD_DIR%" mkdir "%BUILD_DIR%"

call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1

cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS advapi32.lib shell32.lib /Fe:"%BUILD_DIR%\bootstrapper.exe" "%~dp0bootstrapper.c"

if errorlevel 1 (
    echo [ERROR] compile failed
    exit /b 1
)
echo [OK] %BUILD_DIR%\bootstrapper.exe
endlocal
