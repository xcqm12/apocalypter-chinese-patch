@echo off
rem 构建 Apocalypter 汉化插件（使用 Windows 自带 .NET Framework 编译器，无需额外 SDK）
rem 用法：把本仓库 game/ 内容覆盖到游戏目录后，在仓库根目录运行 source\build.cmd
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set GAME_DIR=%~dp0..\game
set OUT=%~dp0Apocalypter.ChinesePatch.dll

if not exist "%GAME_DIR%\BepInEx\core\BepInEx.dll" (
    echo [!] 请先将 game\ 内容安装到游戏目录，或调整本脚本中的 GAME_DIR 路径
    exit /b 1
)

"%CSC%" -nologo -target:library -platform:anycpu "-out:%OUT%" ^
 "-r:%GAME_DIR%\BepInEx\core\BepInEx.dll" ^
 "-r:%GAME_DIR%\BepInEx\core\0Harmony.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.CoreModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.UIModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.VideoModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.TextRenderingModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.TextCoreModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.UI.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\Unity.TextMeshPro.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.IMGUIModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\UnityEngine.ImageConversionModule.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\PlayMaker.dll" ^
 "-r:%GAME_DIR%\Apocalypter_Data\Managed\netstandard.dll" ^
 "%~dp0ChinesePatch.cs"

if errorlevel 1 (
    echo [!] 编译失败
    exit /b 1
)
echo [OK] 构建完成: %OUT%
echo 复制到插件目录...
copy /y "%OUT%" "%GAME_DIR%\BepInEx\plugins\Apocalypter.ChinesePatch.dll" >nul
echo [OK] 已部署到 game\BepInEx\plugins\
