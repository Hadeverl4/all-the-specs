@echo off
rem Builds the app into dist, with the .NET runtime included.
rem Machine-specific settings, such as DOTNET_ROOT, can go in build.local.cmd (not in git).
setlocal
if exist "%~dp0build.local.cmd" call "%~dp0build.local.cmd"
set DOTNET=dotnet
if defined DOTNET_ROOT set DOTNET=%DOTNET_ROOT%\dotnet.exe
"%DOTNET%" publish "%~dp0src\AllTheSpecs" -c Release -r win-x64 --self-contained true -o "%~dp0dist" --nologo -v q
