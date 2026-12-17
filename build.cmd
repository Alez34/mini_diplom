@echo off
setlocal
cd /d "%~dp0"
set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "WPF=%FX%\WPF"
if not exist "%FX%\csc.exe" (
 echo .NET Framework 4.x compiler was not found.
 exit /b 1
)
if not exist bin mkdir bin
"%FX%\csc.exe" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:bin\Provodka.exe /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\WindowsBase.dll" /r:System.Xaml.dll /resource:src\Main.xaml,Main.xaml /resource:src\Edit.xaml,Edit.xaml src\Ledger.cs src\Program.cs
if errorlevel 1 exit /b 1
echo Built bin\Provodka.exe
if /i "%~1"=="test" (
 "%FX%\csc.exe" /nologo /codepage:65001 /target:exe /out:bin\Checks.exe src\Ledger.cs tests\Checks.cs
 if errorlevel 1 exit /b 1
 bin\Checks.exe
 if errorlevel 1 exit /b 1
)
exit /b 0
