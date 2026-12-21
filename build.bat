@echo off
rem Builds NotchBar.exe with the C# compiler that ships inside Windows. Nothing to install.
cd /d "%~dp0"
taskkill /im NotchBar.exe >nul 2>&1
taskkill /im TopBar.exe >nul 2>&1
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 /out:NotchBar.exe /win32manifest:app.manifest /win32icon:assets\NotchBar.ico ^
 /lib:"%FW%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll ^
 /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\System.Management.dll" src\*.cs
if errorlevel 1 (echo Build failed. & pause & exit /b 1)
echo Built NotchBar.exe
start "" NotchBar.exe
