@echo off
rem Builds with the C# compiler that is already part of Windows. No SDK needed.
rem Usage: build.bat         -> bin\so8ujMouseShare.exe
rem        build.bat test    -> also builds and runs the tests
rem        build.bat assets  -> redraws the app icon from the logo
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll /r:System.Core.dll
if not exist bin mkdir bin

set RES=/resource:assets\app.ico,app.ico /resource:assets\logo-white.png,logo-white.png

if /i "%~1"=="assets" (
  "%CSC%" /nologo /target:exe /main:So8uj.MouseShare.MakeAssets %REFS% /out:bin\assets.exe src\*.cs tools\MakeAssets.cs || exit /b 1
  bin\assets.exe || exit /b 1
  echo Assets written to assets\
  exit /b 0
)

"%CSC%" /nologo /target:winexe /optimize+ /warn:4 %REFS% %RES% /win32icon:assets\app.ico /win32manifest:app.manifest /out:bin\so8ujMouseShare.exe src\*.cs || exit /b 1
echo Built bin\so8ujMouseShare.exe

if /i "%~1"=="test" (
  "%CSC%" /nologo /target:exe /main:So8uj.MouseShare.Tests %REFS% /out:bin\tests.exe src\*.cs tests\*.cs || exit /b 1
  bin\tests.exe || exit /b 1
)
