// Runs behind the lesson "React: effects and loading data": node effects.js race|strict|leak|stale|derived|waterfall|visits|same|invalidate|failing
const http = require('http');
const { bundle } = require('./run');
const { withPage } = require('../browser/lib');
const wait = ms => new Promise(r => setTimeout(r, ms));

let js, jsDev, requests = [];
const server = http.createServer((q, s) => {
  const url = new URL(q.url, 'http://x'), start = performance.now(); const entry = { path: q.method === 'GET' ? url.pathname + url.search : `${q.method} ${url.pathname}`, start, end: null, aborted: false };
  const send = (body, ms, code = 200) => { requests.push(entry); q.socket.on('close', () => { if (!entry.end) { entry.aborted = true; } }); s.on('close', () => { if (!s.writableFinished) entry.aborted = true; }); setTimeout(() => { if (s.destroyed) return; entry.end = performance.now(); s.statusCode = code; s.setHeader('content-type', 'application/json'); s.setHeader('cache-control', 'no-store'); s.end(JSON.stringify(body)); }, ms); };
  if (url.pathname === '/') { s.setHeader('content-type', 'text/html'); s.end('<!doctype html><title>t</title><link rel="icon" href="data:,"><div id="app"></div>'); }
  else if (url.pathname === '/search') { const text = url.searchParams.get('q'); send(text.length === 1 ? ['kettle', 'keyboard', 'knife'] : ['kettle', 'keyboard'].filter(x => x.startsWith(text)), text.length === 1 ? 400 : 100); }
  else if (url.pathname === '/missing') { send({ title: 'Not found' }, 5, 404); }
  else { send({ ok: true }, 200); }
});
/** Opens a page of effects.tsx and returns the page's own log, with times from the start of `act`. */
async function run(name, act, { strict = false, dev = false } = {}) {
  return withPage(null, async page => {
    page.on('pageerror', e => console.error(name, e.message));
    await page.goto(`http://localhost:${server.address().port}/`); await page.addScriptTag({ content: dev ? jsDev : js });
    requests = []; const t0 = performance.now(); const p0 = await page.evaluate(([n, s]) => { const t = performance.now(); show(n, s); return t; }, [name, strict]);
    const result = await act(page, t0);
    const log = await page.evaluate(p => window.log.map(([t, x]) => `${Math.round(t - p)}: ${x}`), p0);
    return { result, log, requests: requests.map(r => `${r.path} ${Math.round(r.start - t0)}-${r.aborted ? 'aborted' : r.end ? Math.round(r.end - t0) : '…'}`) };
  });
}
const print = (name, r) => console.log(`${name}\n   requests: ${r.requests.join(' | ') || 'none'}\n   page: ${r.log.join(' | ')}${r.result !== undefined ? `\n   result: ${r.result}` : ''}`);

async function race() {
  for (const name of ['race', 'aborted']) print(name, await run(name, async page => { await page.focus('#q'); await page.keyboard.type('k'); await wait(100); await page.keyboard.type('e'); await wait(600); return `the field says "${await page.inputValue('#q')}", the list ${JSON.stringify(await page.locator('#results li').allTextContents())}`; }));
  print('six letters, 80 ms apart, without a pause', await run('aborted', async page => { await page.focus('#q'); await page.keyboard.type('kettle', { delay: 80 }); await wait(500); }));
  print('six letters, with a pause of 300 ms', await run('debounced', async page => { await page.focus('#q'); await page.keyboard.type('kettle', { delay: 80 }); await wait(700); }));
}
async function strict() {
  for (const [name, options] of [['clean', { dev: true, strict: true }], ['clean', { strict: true }], ['leaking', { dev: true, strict: true }]]) print(`${name}, ${options.dev ? 'development' : 'production'}`, await run(name, async page => { await wait(100); return `${await page.evaluate(() => window.open_)} open`; }, options));
}
async function leak() { for (const name of ['leaking', 'clean']) print(`${name}: five visits`, await run(name, async page => { for (let i = 0; i < 9; i++) { await page.click('#go'); await wait(20); } return `${await page.evaluate(() => window.open_)} open, and the page isn't even on the screen`; })); }
async function stale() { for (const name of ['stale', 'fresh']) print(name, await run(name, async page => { await wait(1020); return `after about 20 ticks the page shows ${await page.textContent('#n')}`; })); }
async function derived() { for (const name of ['effect', 'plain']) print(name, await run(name, async page => { await page.click('#add'); await wait(50); return (await page.evaluate(() => totals)).join(', '); })); }
async function waterfall() { for (const name of ['waterfall', 'parallel']) print(name, await run(name, async (page, t0) => { await page.waitForSelector('#done'); return `complete after ${Math.round(performance.now() - t0)} ms`; })); }
async function visits() { for (const name of ['byHand', 'cached', 'cachedMinute']) print(name, await run(name, async page => { for (const b of ['#order', '#list', '#order']) { await wait(500); await page.click(b); } await wait(500); })); }
async function same() { for (const name of ['threeByHand', 'threeQueries']) print(name, await run(name, async () => { await wait(900); })); }
async function invalidate() { print('after', await run('after', async page => { await page.waitForFunction(() => document.querySelector('#cancel')?.textContent === 'ready'); await wait(100); await page.click('#cancel'); await wait(700); })); }
async function failing() { print('failing', await run('failing', async (page, t0) => { await page.waitForSelector('#error', { timeout: 20000 }); return `the error is on the page after ${Math.round(performance.now() - t0)} ms`; })); }

const jobs = { race, strict, leak, stale, derived, waterfall, visits, same, invalidate, failing };
(async () => {
  [js, jsDev] = await Promise.all([bundle('effects.tsx'), bundle('effects.tsx', '"development"')]);
  await new Promise(r => server.listen(0, r));
  try { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } } finally { server.close(); server.closeAllConnections(); }
})();
