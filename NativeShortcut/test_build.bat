@echo off
setlocal
set SCRIPT_DIR=%~dp0
set VCVARS=
for %%V in (
    "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
    "%ProgramFiles%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
) do (
    if exist %%V if not defined VCVARS set VCVARS=%%~V
)
call "%VCVARS%" >nul
cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS /Fe:"%SCRIPT_DIR%test_shortcut.exe" "%SCRIPT_DIR%test_shortcut.cpp"
exit /b %errorlevel%
