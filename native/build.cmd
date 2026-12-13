@echo off
setlocal
cd /d "%~dp0.."
if not defined VCToolsInstallDir (
  for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do call "%%i\VC\Auxiliary\Build\vcvars64.bat"
)
if not defined VCToolsInstallDir exit /b 2
if not exist out mkdir out
if not defined HAMTYPE_APP set "HAMTYPE_APP=app"
if not exist "%HAMTYPE_APP%" mkdir "%HAMTYPE_APP%"
set "FLAGS=/nologo /utf-8 /std:c++17 /EHsc /permissive- /W4 /O2 /MT /DUNICODE /D_UNICODE /Foout\\"
set "LIBS=ole32.lib oleaut32.lib advapi32.lib user32.lib uuid.lib gdi32.lib comctl32.lib"
if "%2"=="diagnostics" set "FLAGS=%FLAGS% /DHAMTYPE_DIAGNOSTICS"
if "%1"=="installed-test" goto test
if "%1"=="test-only" goto test
rc /nologo /fo out\icons.res native\icons.rc
if errorlevel 1 exit /b 1
cl %FLAGS% /LD native\host.cpp native\registration.cpp out\icons.res /Fe"%HAMTYPE_APP%\HamTypeHost.dll" /link /Brepro /DEF:native\exports.def /IMPLIB:out\HamTypeHost.lib %LIBS%
if errorlevel 1 exit /b 1
cl %FLAGS% /LD native\tip.cpp out\icons.res /Feout\HamTypeInput.dll /link /Brepro /IMPLIB:out\HamTypeInput.lib %LIBS%
if errorlevel 1 exit /b 1
if not "%1"=="test" exit /b 0
:test
cl %FLAGS% tests\tsf.cpp /Feout\tsf.exe /link %LIBS%
if errorlevel 1 exit /b 1
if "%1"=="installed-test" out\tsf.exe --installed
