// System Controls (AMD EcoGuard & MinMem Utility)
// Copyright (C) 2026 zed-py
// Repository: https://github.com/zed-py/System-Controls
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

@echo off
title System Controls v3.1.0 (Beta) - Installer

net session >nul 2>&1
if %errorlevel% equ 0 goto :INSTALL
set "BAT_SELF=%~f0"
powershell -NoProfile -Command "try { Start-Process -FilePath $env:BAT_SELF -Verb RunAs } catch {}"
exit /b

:INSTALL
set "PREBUILT_EXE=%~dp0SystemControls.exe"
set "SRC_CS=%~dp0AmdEcoGuard.cs"
if not exist "%SRC_CS%" if exist "%~dp0AmdEcoGuard.cs.txt" set "SRC_CS=%~dp0AmdEcoGuard.cs.txt"
set "INSTALL_DIR=C:\Program Files\AmdEcoGuard"
set "EXE_PATH=%INSTALL_DIR%\SystemControls.exe"
set "ICO_PATH=%INSTALL_DIR%\SystemControls.ico"
set "UNINSTALL_BAT=%INSTALL_DIR%\Uninstall.bat"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

echo ============================================================
echo   INSTALLING SYSTEM CONTROLS v3.1.0 (Beta)
echo ============================================================

if exist "%EXE_PATH%" "%EXE_PATH%" /exit >nul 2>&1
ping -n 2 127.0.0.1 >nul
taskkill /F /IM SystemControls.exe >nul 2>&1
if not exist "%INSTALL_DIR%" mkdir "%INSTALL_DIR%"

powershell -NoProfile -Command "try { Add-MpPreference -ExclusionPath 'C:\Program Files\AmdEcoGuard' -ErrorAction SilentlyContinue } catch {}" >nul 2>&1

echo [1/4] Generating System Controls app icon ^& compiling executable...
powershell -NoProfile -Command "Add-Type -AssemblyName System.Drawing; $bmp = New-Object System.Drawing.Bitmap(64,64); $g = [System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent); $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.Rectangle(4,4,56,56)), [System.Drawing.Color]::FromArgb(0,225,145), [System.Drawing.Color]::FromArgb(0,130,210), 'ForwardDiagonal'); $g.FillEllipse($bg, 4, 4, 56, 56); $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, 3.5); $g.DrawArc($pen, 14, 14, 36, 36, 140, 260); $g.DrawLine($pen, 32, 32, 44, 20); $g.FillEllipse([System.Drawing.Brushes]::White, 28, 28, 8, 8); $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray(); $fs = [System.IO.File]::Open('C:\Program Files\AmdEcoGuard\SystemControls.ico', 'Create'); $bw = New-Object System.IO.BinaryWriter($fs); $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1); $bw.Write([byte]64); $bw.Write([byte]64); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$png.Length); $bw.Write([uint32]22); $bw.Write($png); $bw.Close()" >nul 2>&1

if exist "%PREBUILT_EXE%" (
    copy /Y "%PREBUILT_EXE%" "%EXE_PATH%" >nul
) else (
    if not exist "%SRC_CS%" (
        echo [ERROR] AmdEcoGuard.cs was not found in: %~dp0
        pause
        exit /b 1
    )
    "%CSC%" /nologo /platform:x64 /optimize+ /target:winexe /out:"%EXE_PATH%" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.ServiceProcess.dll "%SRC_CS%"
    if %errorlevel% neq 0 (
        echo [ERROR] Compilation failed! Check the error printed above.
        pause
        exit /b 1
    )
)

echo [2/4] Creating System Controls shortcuts on Desktop, Start Menu ^& Uninstaller...
> "%UNINSTALL_BAT%" echo @echo off
>> "%UNINSTALL_BAT%" echo net session ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo if %%errorlevel%% neq 0 powershell -NoProfile -Command "Start-Process -FilePath '%%~f0' -Verb RunAs" ^& if %%errorlevel%% neq 0 exit /b
>> "%UNINSTALL_BAT%" echo if exist "C:\Program Files\AmdEcoGuard\SystemControls.exe" "C:\Program Files\AmdEcoGuard\SystemControls.exe" /exit ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo ping -n 2 127.0.0.1 ^>nul
>> "%UNINSTALL_BAT%" echo taskkill /F /IM SystemControls.exe ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo schtasks /Delete /TN "AmdEcoGuard_AutoStart" /F ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo reg delete "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /f ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo del /F /Q "%PUBLIC%\Desktop\System Controls.lnk" ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo rmdir /S /Q "%ProgramData%\Microsoft\Windows\Start Menu\Programs\System Controls" ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo rmdir /S /Q "%ProgramData%\AmdEcoGuard" ^>nul 2^>^&1
>> "%UNINSTALL_BAT%" echo start "" /min cmd /c "ping -n 3 127.0.0.1 ^>nul ^& rmdir /S /Q "C:\Program Files\AmdEcoGuard""
>> "%UNINSTALL_BAT%" echo exit /b

powershell -NoProfile -Command "$ws = New-Object -ComObject WScript.Shell; $sm = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\System Controls'; New-Item -Path $sm -ItemType Directory -Force | Out-Null; $s1 = $ws.CreateShortcut((Join-Path $sm 'System Controls.lnk')); $s1.TargetPath = 'C:\Program Files\AmdEcoGuard\SystemControls.exe'; $s1.IconLocation = 'C:\Program Files\AmdEcoGuard\SystemControls.ico'; $s1.Save(); $s2 = $ws.CreateShortcut((Join-Path $sm 'System Controls Manual.lnk')); $s2.TargetPath = 'C:\Program Files\AmdEcoGuard\SystemControls.exe'; $s2.Arguments = '/manual'; $s2.IconLocation = 'C:\Program Files\AmdEcoGuard\SystemControls.ico'; $s2.Save(); $s3 = $ws.CreateShortcut((Join-Path $sm 'Uninstall System Controls.lnk')); $s3.TargetPath = 'C:\Program Files\AmdEcoGuard\Uninstall.bat'; $s3.Save(); $s4 = $ws.CreateShortcut((Join-Path $env:PUBLIC 'Desktop\System Controls.lnk')); $s4.TargetPath = 'C:\Program Files\AmdEcoGuard\SystemControls.exe'; $s4.IconLocation = 'C:\Program Files\AmdEcoGuard\SystemControls.ico'; $s4.Save()"

echo [3/4] Registering in Windows Installed Apps ^& Auto-Start Task...
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /v "DisplayName" /t REG_SZ /d "System Controls v3.1.0 (Beta) - Power & Memory Suite" /f >nul
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /v "UninstallString" /t REG_SZ /d "\"%UNINSTALL_BAT%\"" /f >nul
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /v "DisplayIcon" /t REG_SZ /d "%ICO_PATH%" /f >nul
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /v "Publisher" /t REG_SZ /d "zed-py" /f >nul
reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AmdEcoGuard" /v "DisplayVersion" /t REG_SZ /d "3.1.0 (Beta)" /f >nul

powershell -NoProfile -Command "$u = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name; $a = New-ScheduledTaskAction -Execute 'C:\Program Files\AmdEcoGuard\SystemControls.exe' -Argument '/autostart'; $t = New-ScheduledTaskTrigger -AtLogOn; $t.Delay = 'PT4S'; $s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Days 3650) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew; $p = New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest; Register-ScheduledTask -TaskName 'AmdEcoGuard_AutoStart' -Action $a -Trigger $t -Settings $s -Principal $p -Force | Out-Null"

echo [4/4] Launching System Controls v3.1.0 (Beta)...
start "" "%EXE_PATH%"
ping -n 3 127.0.0.1 >nul

tasklist /FI "IMAGENAME eq SystemControls.exe" | find /I "SystemControls.exe" >nul
if %errorlevel% equ 0 (
    echo.
    echo [SUCCESS] System Controls v3.1.0 (Beta) installed cleanly and is RUNNING!
) else (
    echo.
    echo [WARNING] Installed, but SystemControls.exe did not stay running. Double-click "System Controls" on Desktop.
)
echo.
pause
exit /b
