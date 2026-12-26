@echo off
setlocal
if "%~1"=="" exit /b 2
set "OUT=%~f1"
if not exist "%OUT%" mkdir "%OUT%"
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 2
cl /nologo /std:c++17 /utf-8 /EHsc /W3 /MT "%~dp0client-features.test.cpp" /Fo"%OUT%\client-features.test.obj" /Fe"%OUT%\client-features.test.exe" /link user32.lib imm32.lib || exit /b 1
"%OUT%\client-features.test.exe"
