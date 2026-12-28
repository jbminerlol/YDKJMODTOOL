@echo off
rem Starts YDKJ Mod Tool through the signed dotnet host (security software that blocks unsigned
rem programs from writing files then lets the tool save your mods). Keep it next to YDKJModTool.dll.
start "" dotnet "%~dp0YDKJModTool.dll" %*
