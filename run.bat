@echo off
setlocal
cd /d %~dp0
if exist publish\LessRetardedFileManager.exe goto LAUNCH
echo Building Less Retarded File Manager first run...
call build-publish.bat
if errorlevel 1 goto FAILED
:LAUNCH
start "" publish\LessRetardedFileManager.exe
goto END
:FAILED
echo Build failed. See output above.
pause
:END
endlocal
