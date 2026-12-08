# Stray Rat in the browser, on your local network

One computer runs a small server. Everyone else on the same Wi-Fi opens a link in their browser. No accounts and nothing to install on the players' machines.

## One-time setup (host computer)

1. Install **Node.js** (LTS) from https://nodejs.org.
2. In Tuanjie, run **Stray Rat → Build Web (WebGL)**. The build goes to `Build/Web`. Run it again whenever the game changes.

## Every time you play

1. Double-click **`start-lan.bat`** in the project folder. It prints two addresses:
   - `http://localhost:8080` — for this computer
   - `http://192.168.x.x:8080` — for the other devices
   The first time, Windows asks about the firewall: allow **Private networks**.
2. On the host computer, open `http://localhost:8080` and click **HOST**. The bar at the top shows the room code (e.g. `K7QD`) and an invite link.
3. The other two players open the invite link, or go to `http://192.168.x.x:8080` and type the code.
4. The host is Rat A, the first joiner is Rat B, the second is the Cat.

Leave the black server window open while you play. Close it (or press Ctrl+C) to stop.

## Playing over the internet (players not on your Wi-Fi)

1. One-time: install cloudflared with `winget install --id Cloudflare.cloudflared`.
2. Build the web version as above (**Stray Rat → Build Web (WebGL)**).
3. Double-click **`start-online.bat`**. It starts the server and prints a link like `https://some-random-words.trycloudflare.com`.
4. Open that link yourself, click **HOST**, and send the invite link to the other players.

The link works only while that window and the server window stay open and the computer stays awake. Each run gives a new link.

## Good to know

- **Keep the host's tab in front.** The host's browser runs the game for everyone; browsers pause hidden tabs, which pauses everyone.
- If the host closes or reloads their tab, the room ends. Host again for a new code.
- Several groups can play at once, each with its own code. A room holds 3 players.
- Use a laptop or desktop (keyboard and mouse). Chrome or Edge work best.
- Port 8080 busy? `node web\server.js 8090` (or `start-lan.bat 8090`).
- Can't connect from another device? Check it's on the same network (not a guest Wi-Fi), that the firewall prompt was allowed, and use the `192.168…` address, not `localhost`. School/office networks sometimes block devices from talking to each other; a phone hotspot works as a fallback.

## How it fits together

- `web/server.js`: one Node process with no npm packages. It serves the landing page (`/`), the room page (`/play`), the WebGL build (`/game/`), and a WebSocket relay at `/ws`.
- The relay only forwards bytes. The host's browser is the game server (NGO host); joiners talk to it through the relay. The frame format matches `Assets/Scripts/StrayRat/Web/SRWebSocketTransport.cs`.
- The game reads `?room=CODE&role=host` from its URL (`SRSessionBootstrap`) and connects to `/ws` on the same address it was loaded from.
- `Assets/WebGLTemplates/StrayRat` is the full-window page template the WebGL build uses.
