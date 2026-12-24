// Runs behind "Blazor: state and JavaScript": node state.js basket|reload|calls|early|listens|paste
const { chromium } = require('playwright');
const { slowly } = require('../browser/lib');
const { withServer, url, wait, get } = require('./run');
const log = async () => JSON.parse(await get('/log'));
async function open(context, p, base = url) { const page = await context.newPage(); await page.goto(base + p); await page.waitForSelector('#next, #set, #theme', { timeout: 20000 }); await wait(200); return page; }

// ---- whose basket is it?
async function basket(browser) {
  for (const mode of ['depth', 'depth-wasm']) for (const kind of ['shared', 'own']) {
    const [ada, grace] = [await browser.newContext(), await browser.newContext()], first = await open(ada, `/${mode}/basket/${kind}`);
    const before = +await first.textContent('#basket'); await first.click('#buy'); await first.click('#buy'); await wait(150);
    const second = await open(ada, `/${mode}/basket/${kind}`), other = await open(grace, `/${mode}/basket/${kind}`), n = async p => +await p.textContent('#basket') - before;
    console.log(`${mode === 'depth' ? 'Server' : 'WebAssembly'}, ${kind === 'shared' ? 'singleton' : 'scoped'}: Ada buys 2, her page shows ${await n(first)}, her second tab ${await n(second)}, Grace ${await n(other)}`); await ada.close(); await grace.close();
  }
}
// ---- the same number in five places, before and after a reload
async function reload(browser) {
  const context = await browser.newContext(), page = await open(context, '/reload'), all = async p => (await Promise.all(['field', 'scoped', 'query', 'storage', 'protected'].map(async id => `${id} ${await p.textContent('#' + id)}`))).join(', ');
  await page.click('#set'); await wait(500); console.log(`set:       ${await all(page)}`); await page.reload(); await page.waitForSelector('#set'); await wait(500); console.log(`reloaded:  ${await all(page)}`);
  const tab = await open(context, '/reload'); await wait(300); console.log(`other tab: ${await all(tab)}`); const raw = await page.evaluate(() => [localStorage.n, localStorage.p]); console.log(`in localStorage: ${raw[0]} and ${raw[1].slice(0, 40)}… (${raw[1].length} characters)`); await context.close();
}
// ---- 100 questions to the browser
async function calls(browser) {
  for (const mode of ['depth', 'depth-wasm']) {
    const slow = await slowly(8095), context = await browser.newContext(), page = await open(context, `/${mode}/calls/x`, `http://localhost:${slow.port}`); await wait(800); const took = [];
    for (const b of ['single', 'batch']) { await page.evaluate(() => { document.getElementById('took').dataset.old = document.getElementById('took').textContent; }); const old = await page.textContent('#took'); await page.click('#' + b); await page.waitForFunction(o => { const t = document.getElementById('took').textContent; return t && t !== o; }, old, { timeout: 20000 }); took.push(`${b} ${await page.textContent('#took')}`); }
    console.log(`${mode === 'depth' ? 'Server' : 'WebAssembly'}: ${took.join(', ')}`); await context.close(); slow.close();
  }
}
// ---- JavaScript before there's a page
async function early(_, app) { const said = []; app.stdout.on('data', d => said.push(String(d))); const r = await fetch(`${url}/early`), t = await r.text(); await wait(300); console.log(`GET /early: ${r.status} with ${t.length} characters. The log says: ${said.join('').split('\n').find(l => l.includes('Exception'))?.trim().slice(0, 330)}`); }
// ---- ten times on the page and away again, then the window changes its size once
async function listens(browser) {
  for (const kind of ['tidy', 'forgets']) {
    const context = await browser.newContext(), page = await open(context, `/depth/listens/${kind}`), errors = []; page.on('console', m => { if (m.type() === 'error') errors.push(m.text().split('\n')[0]); });
    for (let i = 0; i < 20; i++) { await page.click('#next'); await wait(60); }
    await wait(300); await log(); await page.setViewportSize({ width: 900, height: 700 }); await wait(500); const heard = (await log()).length;
    console.log(`${kind}: visited 11 times, on the page now. One resize arrives ${heard} time(s) in .NET${errors.length ? `; ${errors[0].slice(0, 160)}` : ''}`); await context.close();
  }
}
// ---- somebody pastes a long text and goes on working
async function paste(browser, limit) {
  const sizes = limit ? [40000] : [16000, 16300, 16400, 40000];
  for (const mode of limit ? ['depth'] : ['depth', 'depth-wasm']) for (const size of mode === 'depth' ? sizes : [40000]) {
    const context = await browser.newContext(), page = await open(context, `/${mode}/paste/x`), errors = [], bar = []; page.on('console', m => { if (m.type() === 'error') errors.push(m.text().split('\n')[0].replace(/^\[.*?\] /, '')); }); await log();
    await page.click('#other'); await page.click('#other'); await page.fill('#text', 'x'.repeat(size)); await page.evaluate(() => document.getElementById('text').blur());
    for (let i = 0; i < 12; i++) { const c = await page.evaluate(() => { const d = document.getElementById('components-reconnect-modal'); return d ? d.className || 'shown' : ''; }); if (c && bar.at(-1) !== c) bar.push(c); await wait(100); }
    const shown = (await page.inputValue('#text')).length; await page.evaluate(() => document.getElementById('other').click()); await wait(300);
    console.log(`${mode === 'depth' ? 'Server' : 'WebAssembly'}${limit ? ` with a limit of ${limit} bytes` : ''}, ${size} characters: the box shows ${shown}, .NET has ${await page.textContent('#length')}, the counter goes from 2 to ${await page.textContent('#other')}${bar.length ? `, message: ${bar.join(' > ')}` : ''}; ${errors[0]?.slice(0, 170) ?? 'no error'}`); await context.close();
  }
}

const jobs = { basket, reload, calls, early, listens, paste: b => paste(b) }, wanted = process.argv.slice(2).filter(a => !a.startsWith('--')), list = wanted.length ? wanted : Object.keys(jobs);
(async () => {
  const browser = await chromium.launch();
  try {
    await withServer(async app => { for (const j of list) { console.log(`== ${j}`); await jobs[j](browser, app); } });
    if (list.includes('paste')) { process.argv.push('--no-publish'); await withServer(() => paste(browser, 262144), '--limit', '262144'); }
  } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
