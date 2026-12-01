@echo off
setlocal

rem ============================================================
rem 位置参数：
rem   第 1 个：版本类型  full（默认）| light | all
rem   第 2 个：构建配置  release（默认）| debug
rem
rem 用法：
rem   build.cmd                 -> full + release
rem   build.cmd light           -> 便携版（双击直接运行）+ release
rem   build.cmd full            -> 安装版（双击安装/更新）+ release
rem   build.cmd all             -> 两个版本都编
rem   build.cmd light debug     -> 便携版 + 调试构建
rem
rem 输出（按版本分目录，dist\v<version>\）：
rem   dist\v<version>\RemoteHostsManager-v<完整版本>.exe           安装版（默认）
rem   dist\v<version>\RemoteHostsManager-portable-v<完整版本>.exe  便携版
rem ============================================================

set "VER=%~1"
if "%VER%"=="" set "VER=full"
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
echo   installer: %~dp0dist\v<version>\RemoteHostsManager-v*.exe
echo   portable : %~dp0dist\v<version>\RemoteHostsManager-portable-v*.exe

if "%~1"=="" pause
