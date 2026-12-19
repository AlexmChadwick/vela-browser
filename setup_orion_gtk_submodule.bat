@echo off
cd %~dp0
REM Fetches external/vcpkg. The core module (external/orion-gtk) is part of
REM this repository; its Linux-only nested dependencies are provided by vcpkg
REM on Windows (ORION_USE_SYSTEM_DEPS=ON).
git submodule update --init

call "%~dp0noenv_update_core_module.bat" || exit /b