@echo off
rem Build a single exe with the C# compiler that ships with Windows (.NET Framework 4).
rem Usage: build.bat        -> builds the app; output is named "<Korean app name> v<version>.exe"
rem        build.bat test   -> builds and runs the logic tests
rem        build.bat icon   -> regenerates src\app.ico
rem Keep this file ASCII only: cmd reads .bat files in the console code page, so non-ASCII text breaks parsing.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set RES=/resource:src\words_en.txt,words_en.txt /resource:src\words_ko.txt,words_ko.txt /resource:src\words_community.tsv,words_community.tsv
for %%F in ("%CSC%") do set FW=%%~dpF
set UIA=/r:Accessibility.dll /r:"%FW%WPF\UIAutomationClient.dll" /r:"%FW%WPF\UIAutomationTypes.dll" /r:"%FW%WPF\WindowsBase.dll"

if /i "%1"=="test" goto test
if /i "%1"=="icon" goto icon
if not exist src\app.ico call :icon

"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /out:HanEngAuto.exe ^
  /win32icon:src\app.ico /win32manifest:src\app.manifest %RES% ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll %UIA% ^
  src\Core.cs src\Words.cs src\Guard.cs src\HotKey.cs src\App.cs src\MainForm.cs src\HelpForm.cs src\CaretFinder.cs || exit /b 1
rem Rename to the Korean app name + version (Korean built from char codes)
powershell -NoProfile -Command "$v=(Get-Item HanEngAuto.exe).VersionInfo.ProductVersion; $n=(-join [char[]](0xD55C,0xC601,0x20,0xC790,0xB3D9,0x20,0xC804,0xD658))+' v'+$v+'.exe'; Move-Item -Force HanEngAuto.exe $n; 'Built ' + $n"
exit /b 0

:icon
"%CSC%" /nologo /target:exe /codepage:65001 /out:tools\MakeIcon.exe /r:System.Drawing.dll tools\MakeIcon.cs || exit /b 1
tools\MakeIcon.exe src\app.ico tools\icon_preview.png
del tools\MakeIcon.exe
exit /b 0

:test
"%CSC%" /nologo /target:exe /codepage:65001 /out:test.exe %RES% src\Core.cs src\Words.cs src\Tests.cs || exit /b 1
.\test.exe
set RC=%errorlevel%
del test.exe
exit /b %RC%