@echo off
rem Builds both apps into dist: Temoto.apk to sideload on the phone, Temoto.exe for the PC.
rem Needs the .NET 10 SDK with its Android workload, and the Android SDK. "package nopause" doesn't wait at the end.
setlocal
set "dist=%~dp0dist"
rem Built outside dist, so the unsigned APK that Android's build also makes is never there to pick up.
set "work=%TEMP%\temoto-package"
set "result=0"
if exist "%work%" rmdir /s /q "%work%"
if not exist "%dist%" mkdir "%dist%"

echo Building the phone app...
dotnet publish "%~dp0src\Temoto.Android\Temoto.Android.csproj" -c Release -nologo -v q -o "%work%\apk"
if errorlevel 1 goto phonefailed
copy /y "%work%\apk\com.highverve.temoto-Signed.apk" "%dist%\Temoto.apk" >nul
if errorlevel 1 goto phonefailed
echo Made dist\Temoto.apk
goto pc
:phonefailed
echo FAILED: dist\Temoto.apk was not updated, see above.
set "result=1"

:pc
echo Building the PC app...
dotnet publish "%~dp0src\Temoto.Host\Temoto.Host.csproj" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -nologo -v q -o "%work%\pc"
if errorlevel 1 goto pcfailed
copy /y "%work%\pc\Temoto.exe" "%dist%\Temoto.exe" >nul
if errorlevel 1 goto pclocked
if exist "%dist%\Temoto-new.exe" del "%dist%\Temoto-new.exe"
echo Made dist\Temoto.exe
goto done
:pclocked
rem Windows won't replace a program that's running, so the new one goes beside it.
copy /y "%work%\pc\Temoto.exe" "%dist%\Temoto-new.exe" >nul
if errorlevel 1 goto pcfailed
echo Made dist\Temoto-new.exe, as Temoto.exe is running. Exit it from its tray icon, then replace it with the new one.
set "result=1"
goto done
:pcfailed
echo FAILED: dist\Temoto.exe was not updated, see above.
set "result=1"

:done
if exist "%work%" rmdir /s /q "%work%"
if /i not "%~1"=="nopause" pause
exit /b %result%
