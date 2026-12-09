@echo off
rem Stray Rat: play over the internet. Starts the game server and a Cloudflare tunnel,
rem then prints a public https link. Keep this window open while you play.
setlocal
cd /d "%~dp0"
set PORT=%1
if "%PORT%"=="" set PORT=8080

where node >nul 2>nul
if errorlevel 1 (
  echo Node.js is not installed. Get the LTS version from https://nodejs.org , then run this again.
  pause & exit /b 1
)
where cloudflared >nul 2>nul
if errorlevel 1 (
  echo cloudflared is not installed. Install it with:
  echo     winget install --id Cloudflare.cloudflared
  echo then close this window and run start-online.bat again.
  pause & exit /b 1
)
if not exist "Build\Web\index.html" (
  echo The web build is missing. In Tuanjie run: Stray Rat ^> Build Web ^(WebGL^)
  echo then run start-online.bat again.
  pause & exit /b 1
)

echo Starting the game server on port %PORT% in a second window...
start "Stray Rat server" cmd /k node web\server.js %PORT%
timeout /t 2 /nobreak >nul

echo.
echo Opening the tunnel. Look below for a line like:
echo     https://some-random-words.trycloudflare.com
echo That is your link. Open it yourself, click HOST, and send players the invite link it shows.
echo The link stops working when you close this window, and changes every time you run this.
echo.
cloudflared tunnel --protocol http2 --url http://localhost:%PORT%
pause
