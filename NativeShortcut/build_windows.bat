@echo off
REM ===========================================================================
REM  JumpMeowShortcut.dll - native .lnk shortcut plugin (MSVC x64)
REM  Output goes to Assets/Plugins/Windows/x86_64/
REM ===========================================================================
setlocal

set SCRIPT_DIR=%~dp0
set OUT_DIR=%SCRIPT_DIR%..\Assets\Plugins\Windows\x86_64
if not exist "%OUT_DIR%" mkdir "%OUT_DIR%"

REM  Intermediate .lib/.exp go to a temp dir, not into Assets
set TMP_DIR=%SCRIPT_DIR%build_tmp
if not exist "%TMP_DIR%" mkdir "%TMP_DIR%"

set VCVARS=
for %%V in (
    "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
) do (
    if exist %%V if not defined VCVARS set VCVARS=%%~V
)

if not defined VCVARS (
    echo [ERROR] vcvars64.bat not found. Install Visual Studio 2022 or use x64 Native Tools prompt.
    exit /b 1
)

call "%VCVARS%" >nul

echo Compiling JumpMeowShortcut.dll ...
pushd "%TMP_DIR%"
cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS /LD /Fd:"JumpMeowShortcut.pdb" /Fe:"%OUT_DIR%\JumpMeowShortcut.dll" "%SCRIPT_DIR%JumpMeowShortcut.cpp" ole32.lib shell32.lib shlwapi.lib uuid.lib
set CL_RC=%errorlevel%
popd

if not "%CL_RC%"=="0" (
    echo [ERROR] compile failed.
    exit /b 1
)

REM  Remove linker byproducts so Unity only sees the DLL
del /q "%OUT_DIR%\JumpMeowShortcut.lib" "%OUT_DIR%\JumpMeowShortcut.exp" >nul 2>&1

echo Done: %OUT_DIR%\JumpMeowShortcut.dll
endlocal
