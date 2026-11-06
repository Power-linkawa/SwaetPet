@echo off
chcp 65001 >nul
cd /d "%~dp0"

set "LAZER_DATA=F:\osu-lazer"
set "TARGET=%LAZER_DATA%\rulesets"
set "DLL=osu.Game.Rulesets.SwaetPet.dll"

echo ================================================
echo    swaet 桌宠插件 · 编译并安装
echo ================================================
echo.

tasklist /FI "IMAGENAME eq osu!.exe" 2>nul | find /I "osu!.exe" >nul
if not errorlevel 1 (
    echo [!] osu!lazer 正在运行^^!
    echo     请先【完全退出游戏】，再运行本脚本。
    echo.
    pause
    exit /b 1
)

echo [1/4] 编译 Release 版本 ...
rem ⚠️ 必须先删掉旧的 publish 目录：dotnet publish 走增量时不会重新生成输出文件，
rem    而 copy 会保留源文件时间戳 —— 结果就是「安装完成」但游戏里跑的还是旧 DLL（实测踩到过）。
if exist "publish" rmdir /s /q "publish"
dotnet publish "SwaetPet\SwaetPet.csproj" -c Release -o publish --nologo
if errorlevel 1 goto fail

echo.
echo [2/4] 清理旧文件 / 被 lazer 拉黑的残留 ...
del /q "%TARGET%\%DLL%" 2>nul
del /q "%TARGET%\%DLL%.broken" 2>nul
del /q "%TARGET%\osu.Game.Rulesets.SwaetPetPlugin.dll" 2>nul
del /q "%TARGET%\osu.Game.Rulesets.SwaetPetPlugin.dll.broken" 2>nul

echo.
echo [3/4] 安装到 %TARGET% ...
copy /y "publish\%DLL%" "%TARGET%\" >nul
if errorlevel 1 goto fail

echo.
echo [4/4] 安装完成！
echo.
echo   现在启动 osu!lazer 即可。
echo   进游戏后按 Ctrl+Shift+J 打开侧边栏，在「设置」里填写 API Key。
echo.
pause
exit /b 0

:fail
echo.
echo ============== 失败了 ==============
echo 请把上面的错误信息发出来。
echo.
pause
exit /b 1
