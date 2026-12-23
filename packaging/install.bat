@echo off
setlocal
rem Portable install: copy beside this file into the per-user
rem Programs folder, write binary update mode, make shortcuts
rem in the Penny Admixture Start Menu group, launch.
set "DEST=%LOCALAPPDATA%\Programs\LessRetardedFileManager"
if not exist "%DEST%" mkdir "%DEST%"
copy /Y "%~dp0LessRetardedFileManager.exe" "%DEST%\" >nul
if errorlevel 1 goto FAILED
if exist "%~dp0fonts" xcopy /Y /I "%~dp0fonts" "%DEST%\fonts" >nul
if exist "%~dp0README-ELLIOTT.txt" copy /Y "%~dp0README-ELLIOTT.txt" "%DEST%\" >nul
if not exist "%LOCALAPPDATA%\LessRetardedFileManager" mkdir "%LOCALAPPDATA%\LessRetardedFileManager"
echo binary>"%LOCALAPPDATA%\LessRetardedFileManager\update-mode.txt"
powershell -NoProfile -Command "$g=Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Penny Admixture'; New-Item -ItemType Directory -Force $g | Out-Null; $s=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $g 'Less Retarded File Manager.lnk')); $s.TargetPath=Join-Path $env:LOCALAPPDATA 'Programs\LessRetardedFileManager\LessRetardedFileManager.exe'; $s.WorkingDirectory=Join-Path $env:LOCALAPPDATA 'Programs\LessRetardedFileManager'; $s.Save(); $d=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Less Retarded File Manager.lnk')); $d.TargetPath=$s.TargetPath; $d.WorkingDirectory=$s.WorkingDirectory; $d.Save()"
echo Installed to %DEST%
start "" "%DEST%\LessRetardedFileManager.exe"
goto END
:FAILED
echo Install failed.
exit /b 1
:END
endlocal
