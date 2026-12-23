@echo off
setlocal
rem Publish a binary release from a machine with the build
rem environment and gh auth. Used while GitHub Actions is
rem unavailable on the account; the release workflow in
rem .github\workflows\release.yml does the same thing in CI
rem once Actions runs again. Version comes from the csproj.
cd /d %~dp0..
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" src\LessRetardedFileManager\LessRetardedFileManager.csproj') do set "VERSION=%%v"
if "%VERSION%"=="" goto NOVERSION
echo Publishing version %VERSION%
if exist src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf goto FONTOK
certutil -decode src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Light.ttf.b64 src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Light.ttf >nul
certutil -decode src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf.b64 src\LessRetardedFileManager\fonts\BigShouldersStencilDisplay-Regular.ttf >nul
:FONTOK
dotnet run --project tests\LessRetardedFileManager.Tests
if errorlevel 1 goto FAILED
dotnet run --project test\BinaryUpdateTest
if errorlevel 1 goto FAILED
dotnet publish src\LessRetardedFileManager\LessRetardedFileManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish-release
if errorlevel 1 goto FAILED
if exist package rmdir /s /q package
mkdir package
copy /Y publish-release\LessRetardedFileManager.exe package\ >nul
if exist publish-release\fonts xcopy /Y /I publish-release\fonts package\fonts >nul
copy /Y packaging\install.bat package\ >nul
copy /Y packaging\README-ELLIOTT.txt package\ >nul
set "ZIP=LessRetardedFileManager-v%VERSION%-win-x64.zip"
powershell -NoProfile -Command "Compress-Archive -Path 'package\*' -DestinationPath '%ZIP%' -Force; $sha=[Security.Cryptography.SHA256]::Create(); $fs=[IO.File]::OpenRead('%ZIP%'); $h=([BitConverter]::ToString($sha.ComputeHash($fs))).Replace('-','').ToLower(); $fs.Close(); Set-Content -NoNewline -Path '%ZIP%.sha256' -Value ($h + '  %ZIP%'); Write-Host ($h + '  %ZIP%')"
if errorlevel 1 goto FAILED
set "SETUP=packaging\dist\LessRetardedFileManager-Setup-v%VERSION%.exe"
if exist "%SETUP%" goto HAVESETUP
set "SETUP="
:HAVESETUP
gh release create v%VERSION% %ZIP% %ZIP%.sha256 %SETUP% --repo Penny-Admixture/less-retarded-file-manager --title "Less Retarded File Manager %VERSION%" --notes "Windows build. Run the Setup exe, or unzip and run install.bat, then update any time with the U button. No git, no compiler. Admin prompt is expected: raw NTFS table access needs it. SHA256 checksum is in the .sha256 file and in the asset digest."
if errorlevel 1 goto FAILED
echo Release v%VERSION% published.
goto END
:NOVERSION
echo Could not read Version from the csproj.
goto FAILED
:FAILED
echo Publish failed.
exit /b 1
:END
endlocal
