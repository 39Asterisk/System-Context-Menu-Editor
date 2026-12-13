@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\MSBuild.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FX%\MSBuild.exe" (
  echo .NET Framework 4.8 with MSBuild is required.
  goto failed
)
if /i "%~1"=="icon" goto icon
if /i "%~1"=="test" goto test
"%FX%\MSBuild.exe" NewMenuNames.csproj /nologo /v:minimal /t:Rebuild /p:Configuration=Release
if errorlevel 1 goto failed
echo Build complete. Open the EXE in dist.
goto success

:test
"%FX%\MSBuild.exe" NewMenuNames.csproj /nologo /v:minimal /t:Rebuild /p:Configuration=Tests
if errorlevel 1 goto failed
"build\IntegrationTests.exe"
if errorlevel 1 goto failed
goto success

:icon
if not exist "build" mkdir "build"
"%FX%\csc.exe" /nologo /codepage:65001 /out:build\IconBuilder.exe /lib:"%FX%\WPF" /r:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll tools\Icon.cs
if errorlevel 1 goto failed
"build\IconBuilder.exe" src\Logo.xaml src\App.ico
if errorlevel 1 goto failed

:success
popd
exit /b 0

:failed
popd
exit /b 1
