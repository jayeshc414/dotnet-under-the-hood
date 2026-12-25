// Runs behind the scenario "The page freezes with 10,000 rows": node rows.js open|type|server|find
// Four versions of the order list in client/OrderTable.razor, in a headless Chromium with a quarter of the processor.
const { chromium } = require('playwright');
const { withServer, url, wait, get } = require('./run');
const { slowly } = require('../browser/lib');
const ms = v => `${Math.round(v).toLocaleString('en')} ms`;

const metrics = async cdp => Object.fromEntries((await cdp.send('Performance.getMetrics')).metrics.map(m => [m.name, m.value]));
/** Opens the list and waits for its rows. */
async function open(browser, p, { slow = 4, port } = {}) {
  const context = await browser.newContext(), page = await context.newPage(), cdp = await context.newCDPSession(page); await cdp.send('Performance.enable');
  await page.goto(`${url}/static`); await page.goto(`${url}/rows/page/50`); await page.waitForFunction(() => document.querySelectorAll('tbody tr').length > 5);   // the runtime is in the cache now
  if (slow > 1) await cdp.send('Emulation.setCPUThrottlingRate', { rate: slow });
  await page.addInitScript(() => { addEventListener('DOMContentLoaded', () => { const look = () => { const c = document.querySelector('#count')?.textContent; if (c && !c.startsWith('0 ')) { window.filled = performance.now(); requestAnimationFrame(() => setTimeout(() => { window.shown = performance.now(); })); o.disconnect(); } }, o = new MutationObserver(look); o.observe(document, { subtree: true, childList: true, characterData: true }); }); });
  const before = await metrics(cdp); await page.goto((port ? `http://localhost:${port}` : url) + p, { waitUntil: 'commit' }); await page.waitForFunction(() => window.shown, null, { timeout: 90000 }); const after = await metrics(cdp);
  return { page, cdp, context, before, after, shown: await page.evaluate(() => shown) };
}
/** Types a text at a normal speed and measures how long each letter takes until the next picture. */
async function type(page, text = 'gra', gap = 180) {
  await page.evaluate(() => { window.keys = []; window.gaps = []; let last = performance.now(); window.ticking = true; (function tick() { const now = performance.now(); gaps.push(now - last); last = now; if (ticking) requestAnimationFrame(tick); })();
    new PerformanceObserver(l => l.getEntries().filter(e => e.name === 'keydown').forEach(e => keys.push(e.duration))).observe({ type: 'event', durationThreshold: 16 }); document.querySelector('#search').focus(); });
  for (const c of text) { page.keyboard.press(c); await wait(gap); }
  await page.waitForFunction(t => document.querySelector('#search').value === t, text, { timeout: 60000 }); await wait(900); await page.evaluate(() => new Promise(r => requestAnimationFrame(() => setTimeout(r, 100))));
  return page.evaluate(() => { ticking = false; return { keys, freeze: Math.max(...gaps), count: document.querySelector('#count').textContent, rows: document.querySelectorAll('tbody tr').length }; });
}

// ---- how long does it take until the rows are there, and what does the browser do in that time?
async function openings(browser) {
  for (const [way, count] of [['all', 100], ['all', 1000], ['all', 10000], ['visible', 10000], ['page', 10000]]) {
    const { page, context, before, after, shown } = await open(browser, `/rows/${way}/${count}`), d = k => (after[k] - before[k]) * 1000;
    const api = await page.evaluate(() => { const e = performance.getEntriesByType('resource').find(r => r.name.includes('/api/rows')); return { ms: e.duration, kb: e.encodedBodySize / 1024 }; });
    console.log(`${way.padEnd(8)} ${String(count).padStart(6)} orders: visible after ${ms(shown)}; the API ${ms(api.ms)}, ${Math.round(api.kb)} KB; script ${ms(d('ScriptDuration'))}, styles ${ms(d('RecalcStyleDuration'))}, layout ${ms(d('LayoutDuration'))}; ${(await page.evaluate(() => document.querySelectorAll('*').length)).toLocaleString('en')} elements, JS heap ${Math.round(after.JSHeapUsedSize / 1048576)} MB`); await context.close();
  }
}
// ---- typing "gra" into the search box
async function typing(browser) {
  for (const slow of [4, 1]) for (const [way, count] of [['all', 100], ['all', 1000], ['all', 10000], ['waits', 10000], ['visible', 10000], ['page', 10000]]) {
    const { page, context } = await open(browser, `/rows/${way}/${count}`, { slow }), t = await type(page);
    console.log(`${slow === 4 ? 'slow' : 'fast'} ${way.padEnd(8)} ${String(count).padStart(6)} orders: keys ${t.keys.map(k => Math.round(k)).join(', ')} ms; longest standstill ${ms(t.freeze)}; ${t.count}, ${t.rows} rows in the page`); await context.close();
  }
}
// ---- the same page in the mode InteractiveServer: what goes over the line?
async function server(browser) {
  for (const way of ['all', 'visible']) {
    const line = await slowly(8095, { rtt: 50, mbit: 10 }), before = +await get('/memory'), { page, context, shown } = await open(browser, `/rows-server/${way}/10000`, { slow: 1, port: line.port }), opened = line.bytes.down;
    const after = +await get('/memory'), t = await type(page); console.log(`server ${way.padEnd(8)}: visible after ${ms(shown)}, ${Math.round(opened / 1024).toLocaleString('en')} KB; typing "gra": ${Math.round((line.bytes.down - opened) / 1024).toLocaleString('en')} KB more, longest standstill ${ms(t.freeze)}; ${((after - before) / 1048576).toFixed(1)} MB more memory on the server`); await context.close(); line.close();
  }
}
// ---- what the browser's own search finds
async function find(browser) {
  for (const way of ['all', 'visible', 'page']) { const { page, context } = await open(browser, `/rows/${way}/10000`, { slow: 1 }); await page.evaluate(() => scrollTo(0, 0)); await wait(200); console.log(`${way.padEnd(8)}: Ctrl+F for "109999" ${await page.evaluate(() => window.find('109999')) ? 'finds it' : 'finds nothing'}`); await context.close(); }
}

const jobs = { open: openings, type: typing, server, find };
(async () => { const names = process.argv.slice(2).filter(a => !a.startsWith('--')); await withServer(async () => { const browser = await chromium.launch(); try { for (const n of names.length ? names : Object.keys(jobs)) { console.log(`== ${n}`); await jobs[n](browser); } } finally { await browser.close(); } }); })().catch(e => { console.error(e); process.exit(1); });
