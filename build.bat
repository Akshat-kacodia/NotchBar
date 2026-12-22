@echo off
rem Builds NotchBar.exe with the C# compiler that ships inside Windows. Nothing to install.
cd /d "%~dp0"
taskkill /im NotchBar.exe >nul 2>&1
taskkill /im TopBar.exe >nul 2>&1
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 /out:NotchBar.exe /win32manifest:app.manifest /win32icon:assets\NotchBar.ico ^
 /lib:"%FW%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll ^
 /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\System.Management.dll" /r:"%FW%\System.Security.dll" src\*.cs
if errorlevel 1 (echo Build failed. & (if not defined CI pause) & exit /b 1)
rem The small helper Claude Code runs when an agent asks for permission.
"%FW%\csc.exe" /nologo /target:exe /optimize+ /platform:x64 /out:NotchBarHook.exe /r:"%FW%\System.Security.dll" src\hook\Hook.cs
if errorlevel 1 (echo Build failed. & (if not defined CI pause) & exit /b 1)
echo Built NotchBar.exe
rem On GitHub only the build is needed.
if defined CI exit /b 0
start "" NotchBar.exe
