@echo off
setlocal
rem Builds the two SixPack fixups into the psf directory next to config.json. Requires the x86 MSVC toolset.
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
  for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find VC\Auxiliary\Build\vcvarsall.bat`) do set "VCVARS=%%I"
)
if not defined VCVARS set "VCVARS=C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvarsall.bat"
if not exist "%VCVARS%" (
  echo vcvarsall.bat was not found. Install the MSVC x86 toolset.
  exit /b 1
)
call "%VCVARS%" x86
if errorlevel 1 exit /b 1
call :build OleRegistryReadFixup OleRegistryReadFixup32 "kernel32.lib advapi32.lib"
if errorlevel 1 exit /b 1
call :build MsdevResourceFixup MsdevResourceFixup32 "kernel32.lib"
if errorlevel 1 exit /b 1
exit /b 0

:build
cl /nologo /LD /O2 /W3 /DUNICODE /D_UNICODE /D_CRT_SECURE_NO_WARNINGS "%~dp0%1.cpp" /Fo"%~dp0%1.obj" /link /OUT:"%~dp0..\%2.dll" /IMPLIB:"%~dp0..\%2.lib" %~3
if errorlevel 1 exit /b 1
del /q "%~dp0%1.obj" "%~dp0..\%2.exp" "%~dp0..\%2.lib" "%~dp0..\%2.pdb" 2>nul
exit /b 0
