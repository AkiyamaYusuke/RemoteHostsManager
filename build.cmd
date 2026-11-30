@echo off
setlocal

rem ============================================================
rem 位置参数：
rem   第 1 个：版本类型  light（默认）| full | all
rem   第 2 个：构建配置  release（默认）| debug
rem
rem 用法：
rem   build.cmd                 -> light + release
rem   build.cmd light           -> 轻量版 + release
rem   build.cmd full            -> 完整版 + release
rem   build.cmd all             -> 两个版本都编
rem   build.cmd light debug     -> 轻量版 + 调试构建
rem
rem 输出：
rem   light\dist\RemoteHostsManager.exe
rem   full\dist\RemoteHostsManager.exe   (实现后)
rem ============================================================

set "VER=%~1"
if "%VER%"=="" set "VER=light"
set "CFG=%~2"
if "%CFG%"=="" set "CFG=release"

echo === Building RemoteHostsManager (%VER%, %CFG%) ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" "%VER%" "%CFG%"
if errorlevel 1 (
    echo.
    echo BUILD FAILED
    pause
    exit /b 1
)

echo.
echo BUILD OK
echo   light: %~dp0light\dist\RemoteHostsManager.exe
echo   full : %~dp0full\dist\RemoteHostsManager.exe

if "%~1"=="" pause
