@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo .NET Framework compiler not found.
    exit /b 1
)
if not exist bin mkdir bin
set "flags=/nologo /codepage:65001 /optimize+ /win32manifest:src\timer.manifest /win32icon:src\timer.ico /resource:src\mark.png,mark.png /resource:src\languages.txt,languages.txt"
"%compiler%" %flags% /target:winexe /out:bin\ShutdownTimer.exe src\ShutdownTimer.cs src\Schedule.cs src\Language.cs src\Features.cs src\PreferencesWindow.cs
if errorlevel 1 exit /b 1
if /i not "%~1"=="test" exit /b 0
"%compiler%" %flags% /main:Verify /out:bin\Verify.exe src\ShutdownTimer.cs src\Schedule.cs src\Language.cs src\Features.cs src\PreferencesWindow.cs tests\Verify.cs tests\Features.cs
if errorlevel 1 exit /b 1
bin\Verify.exe
exit /b %errorlevel%
