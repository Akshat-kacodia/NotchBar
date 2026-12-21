@echo off
rem Adds NotchBar to the Start menu and the desktop. To undo it, delete the two shortcuts.
cd /d "%~dp0"
if not exist NotchBar.exe call build.bat
if not exist NotchBar.exe exit /b 1
powershell -NoProfile -Command "$e=(Resolve-Path 'NotchBar.exe').Path; $s=New-Object -ComObject WScript.Shell; foreach($d in 'Programs','Desktop'){ $l=$s.CreateShortcut((Join-Path ([Environment]::GetFolderPath($d)) 'NotchBar.lnk')); $l.TargetPath=$e; $l.WorkingDirectory=(Split-Path $e); $l.IconLocation=$e+',0'; $l.Description='A notch for Windows'; $l.Save() }"
if errorlevel 1 (echo The shortcuts could not be created. & pause & exit /b 1)
echo NotchBar is now in your Start menu and on your desktop.
start "" NotchBar.exe
timeout /t 4 >nul
