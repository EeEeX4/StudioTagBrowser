@echo off
cd /d "%~dp0"
python -I -B manager.py
if errorlevel 1 pause
