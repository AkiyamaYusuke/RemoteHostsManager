@echo off
rem Rebuild is separate: build.cmd release
rem This deploys the newest dist\RemoteHostsManager-light-v*.exe to %USERPROFILE% and restarts it (optional).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy.ps1"
