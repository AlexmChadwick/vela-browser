@echo off
cd %~dp0
REM Fetches external/vcpkg. The core module (external/orion-gtk) is part of
REM this repository; its Linux-only nested dependencies are provided by vcpkg
REM on Windows (ORION_USE_SYSTEM_DEPS=ON).
REM
REM Full first-time setup: fetches the pinned upstream WebKit source, installs
REM every vcpkg dependency (this builds WebKit from source the first time and
REM takes hours; later runs restore it from vcpkg's binary cache), then
REM configures the core module, which needs those dependencies.
git submodule update --init || exit /b
call "%~dp0scripts\fetch_webkit_src.py.cmd" || exit /b
call "%~dp0vcpkg.cmd" install --x-wait-for-lock || exit /b
call "%~dp0noenv_update_core_module.bat" || exit /b