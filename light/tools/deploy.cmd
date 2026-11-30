@echo off
rem Rebuild is separate: build.cmd release
rem This deploys dist\RemoteHostsManager.exe to %USERPROFILE% and restarts it.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy.ps1"
