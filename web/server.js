// Stray Rat — local-network web server + WebSocket relay.
//
// One process, one port (default 8080):
//   /             landing page (host a game / join with a room code)      web/public/
//   /play         room page: room-code bar + the game in an iframe        web/public/play.html
//   /game/...     the Tuanjie WebGL build                                 Build/Web/
//   /ws           relay; protocol must match Assets/Scripts/StrayRat/Web/SRWebSocketTransport.cs
//   /api/info     this machine's LAN addresses (so the host can share a link that works on other devices)
//   /api/room?c=  does a room exist / have a host / have space
//
// No npm packages: the WebSocket server is written against Node's built-in http + crypto.
//
// Usage:  node web/server.js [port]        (or double-click start-lan.bat)

'use strict';

const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');
const crypto = require('crypto');

const PORT = parseInt(process.argv[2] || process.env.PORT || '8080', 10);
const ROOT = path.resolve(__dirname, '..');
const PUBLIC_DIR = path.join(__dirname, 'public');
const GAME_DIR = path.join(ROOT, 'Build', 'Web');
const MAX_CLIENTS = 2;            // host + 2 = the game's 3 players (Rat A, Rat B, Cat)
const MAX_FRAME = 64 * 1024;      // SRWebSocketTransport.BufferSize

// ── frame types (same numbers as SRWebSocketTransport) ─────────────────────
const F_CLIENT_DATA = 0x01;   // host <-> relay: [type][clientId u32 LE][payload]
const F_TO_HOST     = 0x02;   // client -> relay: [type][payload]
const F_HOST_DATA   = 0x02;   // relay -> client: [type][payload]
const F_ASSIGN      = 0x03;   // relay -> peer:   [type][id u32 LE](client: [hostPresent u8])
const F_PEER_JOIN   = 0x04;   // relay -> host:   [type][clientId u32 LE]
const F_PEER_LEAVE  = 0x05;   // relay -> host:   [type][clientId u32 LE]
const F_ERROR       = 0x06;   // relay -> client: [type][0 u32][code u8]  1 = room full, 2 = host left
const F_HOST_REJECT = 0x07;   // relay -> host:   [type]  room already has a host
const F_HOST_READY  = 0x08;   // relay -> client: [type]

const ERR_FULL = 1;
const ERR_HOST_LEFT = 2;

// ── rooms ──────────────────────────────────────────────────────────────────
/** @type {Map<string, {host: Peer|null, clients: Map<number, Peer>, nextId: number, createdAt: number}>} */
const rooms = new Map();

function normRoom(s) {
  return String(s || '').toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 12) || 'DEFAULT';
}

function getRoom(code, create) {
  let r = rooms.get(code);
  if (!r && create) {
    r = { host: null, clients: new Map(), nextId: 1, createdAt: Date.now(), reservedUntil: 0 };
    rooms.set(code, r);
  }
  return r;
}

// A room exists from the moment the host clicks HOST (POST /api/reserve), not just once their game has
// loaded and connected: joiners who open the invite link during the host's loading screen are let in
// and wait for the host. An unused reservation expires after RESERVE_MS.
const RESERVE_MS = 10 * 60 * 1000;

function dropRoomIfEmpty(code) {
  const r = rooms.get(code);
  if (r && !r.host && r.clients.size === 0 && Date.now() > r.reservedUntil) rooms.delete(code);
}

setInterval(() => { for (const code of [...rooms.keys()]) dropRoomIfEmpty(code); }, 60 * 1000).unref();

function u32(n) {
  const b = Buffer.alloc(4);
  b.writeUInt32LE(n >>> 0, 0);
  return b;
}

function log(...a) {
  console.log(new Date().toTimeString().slice(0, 8), ...a);
}

function onPeerOpen(peer) {
  const room = getRoom(peer.room, true);

  if (peer.role === 'host') {
    if (room.host) {
      log(`[${peer.room}] second host refused`);
      peer.send(Buffer.from([F_HOST_REJECT]));
      peer.close();
      return;
    }
    room.host = peer;
    peer.id = 0;
    peer.send(Buffer.concat([Buffer.from([F_ASSIGN]), u32(0)]));
    // Players who opened the join link before the host arrived.
    for (const c of room.clients.values()) {
      peer.send(Buffer.concat([Buffer.from([F_PEER_JOIN]), u32(c.id)]));
      c.send(Buffer.from([F_HOST_READY]));
    }
    log(`[${peer.room}] host connected (${room.clients.size} waiting)`);
    return;
  }

  if (room.clients.size >= MAX_CLIENTS) {
    log(`[${peer.room}] client refused: room full`);
    peer.send(Buffer.concat([Buffer.from([F_ERROR]), u32(0), Buffer.from([ERR_FULL])]));
    peer.close();
    dropRoomIfEmpty(peer.room);
    return;
  }
  peer.id = room.nextId++;
  room.clients.set(peer.id, peer);
  peer.send(Buffer.concat([Buffer.from([F_ASSIGN]), u32(peer.id), Buffer.from([room.host ? 1 : 0])]));
  if (room.host) room.host.send(Buffer.concat([Buffer.from([F_PEER_JOIN]), u32(peer.id)]));
  log(`[${peer.room}] client ${peer.id} joined (${room.clients.size}/${MAX_CLIENTS})${room.host ? '' : ' — waiting for host'}`);
}

function onPeerMessage(peer, data) {
  const room = rooms.get(peer.room);
  if (!room || data.length < 1) return;

  if (peer.role === 'host') {
    if (room.host !== peer) return;
    if (data[0] !== F_CLIENT_DATA || data.length < 6) return;
    const target = room.clients.get(data.readUInt32LE(1));
    if (!target) return;
    const out = Buffer.allocUnsafe(data.length - 4);
    out[0] = F_HOST_DATA;
    data.copy(out, 1, 5);
    target.send(out);
    return;
  }

  if (data[0] !== F_TO_HOST || data.length < 2 || !room.host || peer.id == null) return;
  if (!room.clients.has(peer.id)) return;
  const out = Buffer.allocUnsafe(data.length + 4);
  out[0] = F_CLIENT_DATA;
  out.writeUInt32LE(peer.id, 1);
  data.copy(out, 5, 1);
  room.host.send(out);
}

function onPeerClose(peer) {
  const room = rooms.get(peer.room);
  if (!room) return;

  if (peer.role === 'host') {
    if (room.host !== peer) return;
    room.host = null;
    log(`[${peer.room}] host left — closing room`);
    for (const c of room.clients.values()) {
      c.send(Buffer.concat([Buffer.from([F_ERROR]), u32(0), Buffer.from([ERR_HOST_LEFT])]));
      c.close();
    }
    room.clients.clear();
    room.reservedUntil = 0;
    rooms.delete(peer.room);
    return;
  }

  if (peer.id != null && room.clients.get(peer.id) === peer) {
    room.clients.delete(peer.id);
    if (room.host) room.host.send(Buffer.concat([Buffer.from([F_PEER_LEAVE]), u32(peer.id)]));
    log(`[${peer.room}] client ${peer.id} left`);
  }
  dropRoomIfEmpty(peer.room);
}

// ── minimal RFC 6455 WebSocket (binary frames, ping/pong, close) ───────────
const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';

class Peer {
  constructor(socket, room, role) {
    this.socket = socket;
    this.room = room;
    this.role = role;
    this.id = null;
    this.buf = Buffer.alloc(0);
    this.fragments = null;
    this.closed = false;
  }

  send(payload, opcode = 0x2) {
    if (this.closed || this.socket.destroyed) return;
    const len = payload.length;
    let header;
    if (len < 126) {
      header = Buffer.from([0x80 | opcode, len]);
    } else if (len < 65536) {
      header = Buffer.alloc(4);
      header[0] = 0x80 | opcode; header[1] = 126; header.writeUInt16BE(len, 2);
    } else {
      header = Buffer.alloc(10);
      header[0] = 0x80 | opcode; header[1] = 127; header.writeBigUInt64BE(BigInt(len), 2);
    }
    this.socket.write(Buffer.concat([header, payload]));
  }

  close() {
    if (this.closed) return;
    try { this.send(Buffer.from([0x03, 0xE8]), 0x8); } catch (_) { /* already gone */ }
    this.closed = true;
    this.socket.end();
    setTimeout(() => this.socket.destroy(), 1000).unref();
    onPeerClose(this);
  }

  feed(chunk) {
    this.buf = this.buf.length ? Buffer.concat([this.buf, chunk]) : chunk;
    for (;;) {
      if (this.buf.length < 2) return;
      const b0 = this.buf[0], b1 = this.buf[1];
      const fin = (b0 & 0x80) !== 0;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      let len = b1 & 0x7f;
      let off = 2;
      if (len === 126) {
        if (this.buf.length < 4) return;
        len = this.buf.readUInt16BE(2); off = 4;
      } else if (len === 127) {
        if (this.buf.length < 10) return;
        const big = this.buf.readBigUInt64BE(2);
        if (big > BigInt(MAX_FRAME * 4)) { this.close(); return; }
        len = Number(big); off = 10;
      }
      if (len > MAX_FRAME * 4) { this.close(); return; }
      const maskOff = off;
      if (masked) off += 4;
      if (this.buf.length < off + len) return;

      let payload = this.buf.subarray(off, off + len);
      if (masked) {
        const m = this.buf.subarray(maskOff, maskOff + 4);
        const unmasked = Buffer.allocUnsafe(len);
        for (let i = 0; i < len; i++) unmasked[i] = payload[i] ^ m[i & 3];
        payload = unmasked;
      } else {
        payload = Buffer.from(payload);
      }
      this.buf = this.buf.subarray(off + len);

      if (opcode === 0x8) { this.close(); return; }
      if (opcode === 0x9) { this.send(payload, 0xA); continue; }   // ping -> pong
      if (opcode === 0xA) continue;                                 // pong
      if (opcode === 0x0) {                                         // continuation
        if (!this.fragments) continue;
        this.fragments.push(payload);
        if (fin) { const all = Buffer.concat(this.fragments); this.fragments = null; onPeerMessage(this, all); }
        continue;
      }
      if (opcode === 0x2 || opcode === 0x1) {
        if (!fin) { this.fragments = [payload]; continue; }
        if (opcode === 0x2) onPeerMessage(this, payload);
      }
    }
  }
}

function handleUpgrade(req, socket) {
  const url = new URL(req.url, 'http://x');
  const key = req.headers['sec-websocket-key'];
  if (url.pathname !== '/ws' || !key || String(req.headers.upgrade).toLowerCase() !== 'websocket') {
    socket.end('HTTP/1.1 400 Bad Request\r\n\r\n');
    return;
  }
  const accept = crypto.createHash('sha1').update(key + WS_GUID).digest('base64');
  socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n'
             + 'Sec-WebSocket-Accept: ' + accept + '\r\n\r\n');
  socket.setNoDelay(true);

  const role = url.searchParams.get('role') === 'host' ? 'host' : 'client';
  const peer = new Peer(socket, normRoom(url.searchParams.get('room')), role);
  socket.on('data', (c) => { try { peer.feed(c); } catch (e) { log('ws error', e.message); peer.close(); } });
  socket.on('close', () => { if (!peer.closed) { peer.closed = true; onPeerClose(peer); } });
  socket.on('error', () => { /* 'close' follows */ });
  onPeerOpen(peer);
}

// ── static files ──────────────────────────────────────────────────────────
const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'application/javascript', '.css': 'text/css',
  '.json': 'application/json', '.wasm': 'application/wasm', '.data': 'application/octet-stream',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.ico': 'image/x-icon', '.svg': 'image/svg+xml',
  '.mem': 'application/octet-stream', '.otf': 'font/otf', '.symbols.json': 'application/json',
};

function sendFile(res, file) {
  fs.stat(file, (err, st) => {
    if (err || !st.isFile()) { res.writeHead(404, { 'Content-Type': 'text/plain' }); res.end('Not found'); return; }
    let name = file, enc = null;
    if (name.endsWith('.gz')) { enc = 'gzip'; name = name.slice(0, -3); }
    else if (name.endsWith('.br')) { enc = 'br'; name = name.slice(0, -3); }
    const headers = {
      'Content-Type': MIME[path.extname(name).toLowerCase()] || 'application/octet-stream',
      'Content-Length': st.size,
      'Cache-Control': 'no-cache',
    };
    if (enc) headers['Content-Encoding'] = enc;
    res.writeHead(200, headers);
    fs.createReadStream(file).pipe(res);
  });
}

function safeJoin(base, rel) {
  let decoded;
  try { decoded = decodeURIComponent(rel); } catch (_) { return null; }
  const p = path.normalize(path.join(base, decoded));
  return p === base || p.startsWith(base + path.sep) ? p : null;
}

function lanAddresses() {
  const out = [];
  for (const [name, list] of Object.entries(os.networkInterfaces())) {
    for (const a of list || []) {
      if (a.family !== 'IPv4' && a.family !== 4) continue;
      if (a.internal || a.address.startsWith('169.254.')) continue;
      out.push({ name, address: a.address });
    }
  }
  // Wi-Fi / Ethernet first; virtual adapters (WSL, Docker, VPN) last.
  const virt = /vethernet|wsl|docker|virtual|vmware|vbox|hyper-v|loopback|tailscale|zerotier/i;
  out.sort((a, b) => (virt.test(a.name) ? 1 : 0) - (virt.test(b.name) ? 1 : 0));
  return out;
}

function json(res, obj) {
  res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-cache' });
  res.end(JSON.stringify(obj));
}

const server = http.createServer((req, res) => {
  const url = new URL(req.url, 'http://x');
  const p = url.pathname;

  if (p === '/api/info') {
    return json(res, { port: PORT, addresses: lanAddresses(), gameBuilt: fs.existsSync(path.join(GAME_DIR, 'index.html')) });
  }
  if (p === '/api/reserve' && req.method === 'POST') {
    const code = normRoom(url.searchParams.get('c'));
    const r = getRoom(code, false);
    if (r && (r.host || r.clients.size > 0 || Date.now() <= r.reservedUntil)) return json(res, { ok: false });
    getRoom(code, true).reservedUntil = Date.now() + RESERVE_MS;
    log(`[${code}] room reserved`);
    return json(res, { ok: true, code });
  }
  if (p === '/api/room') {
    const r = rooms.get(normRoom(url.searchParams.get('c')));
    return json(res, { exists: !!r, host: !!(r && r.host), players: r ? (r.host ? 1 : 0) + r.clients.size : 0,
                       full: !!(r && r.clients.size >= MAX_CLIENTS) });
  }
  if (p === '/' || p === '/index.html') return sendFile(res, path.join(PUBLIC_DIR, 'index.html'));
  if (p === '/play' || p === '/play.html') return sendFile(res, path.join(PUBLIC_DIR, 'play.html'));
  if (p === '/game' ) { res.writeHead(302, { Location: '/game/' + url.search }); return res.end(); }
  if (p.startsWith('/game/')) {
    if (!fs.existsSync(path.join(GAME_DIR, 'index.html'))) {
      res.writeHead(503, { 'Content-Type': 'text/html; charset=utf-8' });
      return res.end('<body style="font:16px sans-serif;background:#111;color:#eee;padding:2em">'
        + 'The web build is missing. In Tuanjie run <b>Stray Rat → Build Web (WebGL)</b> (output: Build/Web), then reload.</body>');
    }
    let rel = p.slice('/game/'.length);
    if (rel === '' || rel.endsWith('/')) rel += 'index.html';
    const f = safeJoin(GAME_DIR, rel);
    return f ? sendFile(res, f) : (res.writeHead(403), res.end());
  }
  const f = safeJoin(PUBLIC_DIR, p.slice(1));
  return f ? sendFile(res, f) : (res.writeHead(403), res.end());
});

server.on('upgrade', handleUpgrade);
server.listen(PORT, '0.0.0.0', () => {
  console.log('');
  console.log('  STRAY RAT — local network server');
  console.log('  ---------------------------------');
  console.log(`  On this computer:   http://localhost:${PORT}`);
  for (const a of lanAddresses()) console.log(`  Other devices:      http://${a.address}:${PORT}    (${a.name})`);
  if (!fs.existsSync(path.join(GAME_DIR, 'index.html'))) {
    console.log('');
    console.log('  ! Build/Web is missing — run "Stray Rat > Build Web (WebGL)" in Tuanjie first.');
  }
  console.log('');
  console.log('  Leave this window open while people play. Ctrl+C to stop.');
  console.log('');
});
server.on('error', (e) => {
  if (e.code === 'EADDRINUSE') console.error(`Port ${PORT} is already in use. Try: node web/server.js 8090`);
  else console.error(e);
  process.exit(1);
});
