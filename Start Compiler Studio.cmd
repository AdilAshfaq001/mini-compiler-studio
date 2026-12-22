@echo off
rem Double-click to launch Mini Compiler Studio.
if exist "%~dp0dist\MiniCompilerStudio.exe" (
    start "" "%~dp0dist\MiniCompilerStudio.exe"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run.ps1"
)
