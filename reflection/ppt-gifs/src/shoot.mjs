// 用 CDP 逐帧截图：node shoot.mjs <page.html> <outDir> <frames> <w> <h> [fps]
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';

const [, , pagePath, outDir, nFrames, W, H] = process.argv;
const N = +nFrames, w = +W, h = +H;
mkdirSync(outDir, { recursive: true });

const CHROME = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const port = 9333;
const chrome = spawn(CHROME, [
  '--headless=new', `--remote-debugging-port=${port}`, '--disable-gpu',
  '--hide-scrollbars', '--no-first-run', '--no-default-browser-check',
  '--user-data-dir=/tmp/cdp-shot-profile', '--allow-file-access-from-files',
  'about:blank'
], { stdio: 'ignore' });

async function waitVersion() {
  for (let i = 0; i < 100; i++) {
    try {
      const r = await fetch(`http://127.0.0.1:${port}/json/version`);
      if (r.ok) return;
    } catch {}
    await sleep(120);
  }
  throw new Error('chrome did not start');
}
await waitVersion();

const tgt = await (await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: 'PUT' })).json();
const ws = new WebSocket(tgt.webSocketDebuggerUrl);
await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });

let id = 0;
const pending = new Map();
const events = [];
ws.onmessage = (ev) => {
  const m = JSON.parse(ev.data);
  if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
  else if (m.method) events.push(m);
};
const send = (method, params = {}) => new Promise((res) => {
  const i = ++id;
  pending.set(i, res);
  ws.send(JSON.stringify({ id: i, method, params }));
});

await send('Page.enable');
await send('Runtime.enable');
await send('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: 2, mobile: false });
await send('Page.navigate', { url: 'file://' + pagePath });
for (let i = 0; i < 200 && !events.some(e => e.method === 'Page.loadEventFired'); i++) await sleep(50);
await sleep(400);
await send('Runtime.evaluate', { expression: 'document.fonts.ready.then(()=>1)', awaitPromise: true });

for (let i = 0; i < N; i++) {
  await send('Runtime.evaluate', {
    expression: `new Promise(r=>{seek(${i});requestAnimationFrame(()=>requestAnimationFrame(r));})`,
    awaitPromise: true
  });
  const shot = await send('Page.captureScreenshot', { format: 'png' });
  if (!shot.result?.data) throw new Error('no data at frame ' + i);
  writeFileSync(`${outDir}/f${String(i).padStart(3, '0')}.png`, Buffer.from(shot.result.data, 'base64'));
  if (i % 10 === 0) process.stdout.write(`\r${outDir} ${i}/${N}`);
}
console.log(`\r${outDir} done (${N})`);
ws.close();
chrome.kill();
process.exit(0);
