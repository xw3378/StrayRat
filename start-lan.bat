@echo off
rem Stray Rat: local-network web server. Double-click to start; close the window to stop.
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo Node.js is not installed. Get the LTS version from https://nodejs.org , then run this again.
  pause
  exit /b 1
)
if not exist "Build\Web\index.html" (
  echo The web build is missing. In Tuanjie run: Stray Rat ^> Build Web ^(WebGL^)
  echo The server will start anyway; reload the page after the build finishes.
  echo.
)
node web\server.js %*
pause
