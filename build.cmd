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
rem 输出：
rem   dist\RemoteHostsManager-portable-v<版本>.exe   (便携，不安装)
rem   dist\RemoteHostsManager-v<版本>.exe            (安装版，默认)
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
echo   installer: %~dp0dist\RemoteHostsManager-v*.exe
echo   portable : %~dp0dist\RemoteHostsManager-portable-v*.exe

if "%~1"=="" pause
