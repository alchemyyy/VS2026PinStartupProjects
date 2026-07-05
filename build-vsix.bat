@echo off
setlocal

pushd "%~dp0" >nul

dotnet build "VS2026PinStartupProjects.slnx" -c Release
if errorlevel 1 (
    popd >nul
    exit /b 1
)

echo.
echo VSIX artifact:
echo %CD%\bin\Release\net472\VS2026PinStartupProjects.vsix

popd >nul
exit /b 0
