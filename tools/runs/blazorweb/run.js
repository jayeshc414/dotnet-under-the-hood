// Runs behind the lessons on Blazor in depth: node run.js first|phone|twice|stream|database|auto|again|clicks|memory|tunnel
// Publishes the app in this folder (skip that with --no-publish), starts it and looks at it with a headless Chromium.
const { spawn, execFileSync } = require('child_process');
const path = require('path');
const { chromium } = require('playwright');
const { slowly } = require('../browser/lib');
const url = 'http://localhost:8095', wait = ms => new Promise(r => setTimeout(r, ms));
const get = async p => (await fetch(url + p)).text();

/** Publishes and starts the app; `work` gets the running process. */
async function withServer(work, ...options) {
  if (!process.argv.includes('--no-publish')) execFileSync('dotnet', ['publish', 'server', '-c', 'Release', '-o', 'publish', '-v', 'q', '--nologo'], { cwd: __dirname, stdio: ['ignore', 'ignore', 'inherit'] });
  const app = spawn('dotnet', ['server.dll', '--urls', url, ...options], { cwd: path.join(__dirname, 'publish'), stdio: ['ignore', 'pipe', 'inherit'] });
  try { await new Promise((resolve, reject) => { app.stdout.on('data', d => { if (String(d).includes('Now listening')) resolve(); }); app.on('exit', c => reject(new Error(`the app stopped with code ${c}`))); }); return await work(app); }
  finally { app.removeAllListeners('exit'); app.kill(); }
}
/** Notes in the page when the first text, the orders and the first counted click appear, and who renders. */
const watcher = () => {
  window.seen = {}; const note = k => { seen[k] ??= Math.round(performance.now()); };
  const look = () => {
    const where = document.getElementById('where')?.textContent; if (where) { note('text'); if (seen.last !== where) { seen.last = where; (seen.where ??= []).push(`${where} ${Math.round(performance.now())}`); } }
    const now = document.getElementById('orders') ? 'orders' : document.getElementById('loading') ? 'loading' : ''; if (now && seen.shown !== now) { seen.shown = now; (seen.shows ??= []).push(`${now} ${Math.round(performance.now())}`); if (now === 'orders') note('orders'); }
    const b = document.getElementById('add'); if (b && b.textContent !== '0') note('clicked');
  };
  new MutationObserver(look).observe(document, { subtree: true, childList: true, characterData: true });
  window.clicking = setInterval(() => { if (!seen.clicked) document.getElementById('add')?.click(); }, 10);
};
/** One visit over a line with a round trip of 100 ms and 10 Mbit/s. */
async function visit(context, port, p, { limit = 15000, clicks = true } = {}) {
  const page = await context.newPage(); await page.addInitScript(watcher);
  await page.goto(`http://localhost:${port}${p}`, { waitUntil: 'commit' });
  if (clicks) await page.waitForFunction(() => seen.clicked && seen.orders, null, { timeout: limit }).catch(() => { }); else { await page.waitForFunction(() => seen.orders); await wait(500); }
  return { page, seen: await page.evaluate(() => { clearInterval(clicking); return seen; }) };
}
const line = (name, s, bytes) => `${name.padEnd(15)} text ${String(s.text).padStart(5)}  orders ${String(s.orders).padStart(5)}  a click counts ${String(s.clicked ?? 'never').padStart(5)}${bytes ? `  ${Math.round(bytes / 1024)} KB` : ''}   ${s.shows.join(' > ')}   ${s.where.join(' > ')}`;

// ---- the first visit in every mode, with an empty cache
async function first(browser) {
  for (const p of ['/static', '/server', '/wasm', '/auto', '/server/plain', '/wasm/plain']) {
    const slow = await slowly(8095), context = await browser.newContext();
    const { seen } = await visit(context, slow.port, p, { clicks: p !== '/static' }); console.log(line(p, seen, slow.bytes.down)); await context.close(); slow.close();
  }
}
// ---- the same as a phone: 4 Mbit/s, a round trip of 150 ms, a quarter of the processor
async function phone(browser) {
  for (const p of ['/wasm/plain', '/wasm', '/server', '/auto', '/static']) {
    const slow = await slowly(8095, { rtt: 150, mbit: 4 }), context = await browser.newContext(), page = await context.newPage(); await page.addInitScript(watcher);
    const cdp = await context.newCDPSession(page); await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 }); await page.goto(`http://localhost:${slow.port}${p}`, { waitUntil: 'commit' });
    await page.waitForFunction(clicks => seen.orders && (seen.clicked || !clicks), p !== '/static', { timeout: 40000 }).catch(() => { }); console.log(line(p, await page.evaluate(() => { clearInterval(clicking); return seen; }), slow.bytes.down)); await context.close(); slow.close();
  }
}
// ---- how often are the orders loaded, and does the page flicker?
async function twice(browser) {
  for (const p of ['/server/plain', '/server', '/server/kept', '/wasm/plain', '/wasm', '/wasm/kept']) {
    const slow = await slowly(8095), context = await browser.newContext(); await get('/loads');
    const { seen } = await visit(context, slow.port, p); await wait(400); console.log(`${p.padEnd(15)} ${await get('/loads')} load(s)   ${seen.shows.join(' > ')}`); await context.close(); slow.close();
  }
}
// ---- a static page with slow data, as a whole and streamed
async function stream(browser) {
  for (const p of ['/slow', '/streamed']) { const slow = await slowly(8095), context = await browser.newContext(); const { seen } = await visit(context, slow.port, p, { clicks: false }); console.log(line(p, seen)); await context.close(); slow.close(); }
}
// ---- a component that asks for the database, on two visits
async function database(browser) {
  for (const p of ['/wasm/database', '/auto/database']) { const context = await browser.newContext(); for (const n of [1, 2]) {
    const page = await context.newPage(), errors = []; page.on('console', m => { if (m.type() === 'error') errors.push(m.text().split('\n')[0]); }); await page.goto(url + p); await wait(3000);
    console.log(`${p}, visit ${n}: ${await page.textContent('#where').catch(() => '?')}, "${await page.textContent('#orders').catch(() => '?')}"   ${errors[0]?.slice(0, 220) ?? 'no errors'}`); await page.close(); } await context.close(); }
}
// ---- the second visit with "auto"
async function auto(browser) {
  const slow = await slowly(8095), context = await browser.newContext();
  for (const n of ['first visit', 'second visit']) { const before = slow.bytes.down; const { seen, page } = await visit(context, slow.port, '/auto'); await wait(4000); console.log(`${n}: ${line('/auto', seen, slow.bytes.down - before)}`); await page.close(); }
  slow.close(); await context.close();
}
// ---- what makes "auto" start on the server again? Not an empty cache: Blazor notes in localStorage that it was loaded.
async function again(browser) {
  const context = await browser.newContext();
  const who = async (name, clear) => { const page = await context.newPage(), cdp = await context.newCDPSession(page); await page.goto(`${url}/static`); if (clear) await clear(cdp, page); await page.goto(`${url}/auto`); await wait(2500); console.log(`${name.padEnd(20)} ${await page.textContent('#where')}`); await page.close(); };
  await who('first visit'); await who('second visit'); await who('cache emptied', c => c.send('Network.clearBrowserCache'));
  await who('all data deleted', async (c, p) => { await c.send('Network.clearBrowserCache'); await p.evaluate(() => localStorage.clear()); }); await context.close();
}
// ---- one click, answered by the server or by the browser
async function clicks(browser) {
  for (const p of ['/server', '/wasm']) {
    const slow = await slowly(8095), context = await browser.newContext(), { page } = await visit(context, slow.port, p); await wait(500);
    const times = await page.evaluate(async () => { const b = document.getElementById('add'), t = []; for (let i = 0; i < 9; i++) { const s = performance.now(); await new Promise(r => { const o = new MutationObserver(() => { o.disconnect(); r(); }); o.observe(b, { subtree: true, childList: true, characterData: true }); b.click(); }); t.push(performance.now() - s); await new Promise(r => setTimeout(r, 50)); } return t.sort((a, b) => a - b); });
    console.log(`${p}: a click takes ${times[4].toFixed(1)} ms`); await context.close(); slow.close();
  }
}
// ---- what 50 open pages cost the server
async function memory(browser) {
  for (const p of ['/wasm', '/server']) {
    const warm = await browser.newContext(); await visit(warm, 8095, p); await warm.close(); await wait(500);
    const before = +await get('/memory'), context = await browser.newContext();
    await Promise.all(Array.from({ length: 50 }, () => visit(context, 8095, p))); await wait(500);
    console.log(`${p}: 50 open pages hold ${((+await get('/memory') - before) / 1024 / 50).toFixed(0)} KB each on the server`); await context.close();
  }
}
// ---- the line breaks for three seconds
async function tunnel(browser) {
  for (const p of ['/server', '/wasm']) {
    const slow = await slowly(8095), context = await browser.newContext(), { page } = await visit(context, slow.port, p); await wait(300);
    const count = () => page.textContent('#add'); const before = await count();
    slow.cut(); await wait(100); for (let i = 0; i < 3; i++) { await page.evaluate(() => document.getElementById('add').click()); await wait(100); }
    const during = await count(); await wait(500); const overlay = await page.evaluate(() => document.getElementById('components-reconnect-modal')?.className ?? 'no overlay');
    slow.mend(); await wait(6000); const after = await count(); await page.evaluate(() => document.getElementById('add').click()); await wait(400);
    console.log(`${p}: ${before} before, ${during} after three clicks without a line (${overlay}), ${after} when it is back, ${await count()} after another click`); await context.close(); slow.close();
  }
}

const jobs = { first, phone, twice, stream, database, auto, again, clicks, memory, tunnel }, wanted = process.argv.slice(2).filter(a => !a.startsWith('--'));
if (require.main === module) withServer(async () => { const browser = await chromium.launch(); try {
  // The first request of a mode compiles its code on the server. That's not what we want to measure.
  for (const p of ['/static', '/server', '/server/kept', '/wasm', '/wasm/kept', '/auto']) { const c = await browser.newContext(); await visit(c, 8095, p, { clicks: p !== '/static' }); await c.close(); }
  for (const j of wanted.length ? wanted : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](browser); } } finally { await browser.close(); } }).catch(e => { console.error(e); process.exitCode = 1; });
module.exports = { withServer, url, wait, get };
