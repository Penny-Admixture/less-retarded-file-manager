@echo off
setlocal
cd /d %~dp0
where dotnet >nul 2>&1
if errorlevel 1 goto NODOTNET
if exist src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf goto FONTOK
certutil -decode src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Light.ttf.b64 src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Light.ttf >nul
certutil -decode src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf.b64 src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf >nul
:FONTOK
certutil -decode src\LessRetardedFileManager\app.ico.b64 src\LessRetardedFileManager\app.ico >nul
dotnet publish src\LessRetardedFileManager\LessRetardedFileManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
if errorlevel 1 goto FAILED
echo Published to publish\LessRetardedFileManager.exe
goto END
:NODOTNET
echo dotnet SDK not found on PATH. Install the .NET 8 SDK first.
exit /b 1
:FAILED
echo Publish failed. See output above.
exit /b 1
:END
endlocal
