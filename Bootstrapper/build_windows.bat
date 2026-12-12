@echo off
REM ===========================================================================
REM  JumpMeow 原生引导器 —— Windows 构建
REM
REM  需要 Visual Studio（MSVC）。用 x64 Native Tools 命令行跑这个脚本，
REM  或者直接双击（脚本会自己找 vcvars64.bat）。
REM ===========================================================================
setlocal

set BUILD_DIR=%~dp0build
if not exist "%BUILD_DIR%" mkdir "%BUILD_DIR%"

REM ---- 找 vcvars64.bat ----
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
    echo [错误] 找不到 vcvars64.bat，请先安装 Visual Studio 2022 或在 "x64 Native Tools" 里打开命令行。
    exit /b 1
)

call "%VCVARS%" >nul

echo [1/2] 编译 bootstrapper.exe ...
cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS advapi32.lib shell32.lib ^
   /Fe:"%BUILD_DIR%\bootstrapper.exe" ^
   "%~dp0bootstrapper.c"

if errorlevel 1 (
    echo [错误] 编译失败。
    exit /b 1
)

echo [2/2] 生成安装包 setup.exe ...
python "%~dp0..\Tools\mkpkg.py" ^
   --exe "%BUILD_DIR%\bootstrapper.exe" ^
   --out "%BUILD_DIR%\setup.exe" ^
   --run "JumpMeowSetup.exe" ^
   --add "%BUILD_DIR%\payload"

if errorlevel 1 (
    echo [错误] 打包失败。
    exit /b 1
)

echo 完成：%BUILD_DIR%\setup.exe
endlocal
