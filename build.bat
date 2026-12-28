@echo off
rem Double-click this after changing the code. It uses the C# compiler that comes with Windows.
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32res:src\pc.res /r:System.ServiceProcess.dll /r:System.Management.dll /r:Microsoft.CSharp.dll /out:Sweepora.exe src\App.cs src\Prefs.cs src\Boot.cs src\CDriveCleaner.cs src\Controls.cs src\MainForm.cs src\Deep.cs src\Pro.cs src\Progress.cs src\Space.cs src\Heat.cs src\DriveJunk.cs
if errorlevel 1 (echo. & echo Build failed. See the errors above.) else (echo Built: Sweepora.exe)
pause
