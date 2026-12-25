@echo off
rem Builds VAG-M73-Cluster-Tool.exe with the C# compiler that comes with Windows (.NET Framework 4)
cd /d "%~dp0src"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /optimize+ /target:winexe /win32icon:app.ico /resource:logo.png,logo.png /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:..\VAG-M73-Cluster-Tool.exe MainForm.cs Controls.cs Engine.cs Firmware.cs Asm.cs Trip.cs Rewrite.cs
pause
