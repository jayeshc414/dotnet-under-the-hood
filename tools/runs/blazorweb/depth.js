// Runs behind "Blazor components in depth": node depth.js life|steps|clock|route|callback|stays|errors
// Every job looks at a small component from the folder client/, in the mode InteractiveServer without prerendering.
const { chromium } = require('playwright');
const { withServer, url, wait, get } = require('./run');
const log = async () => JSON.parse(await get('/log'));

/** Opens a page and waits until it's alive. */
async function open(context, p) { const page = await context.newPage(); await page.goto(url + p); await page.waitForSelector('#next, #name'); await wait(150); return page; }
/** Notes every text that `selector` ever shows, with the milliseconds since the call. */
const watch = (page, selector) => page.evaluate(q => { const start = performance.now(), look = () => { const t = document.querySelector(q)?.textContent; if (seen.at(-1)?.[1] !== t) seen.push([Math.round(performance.now() - start), t]); }; window.seen = []; look(); new MutationObserver(look).observe(document.body, { subtree: true, childList: true, characterData: true }); }, selector);

// ---- the life of a component, in its own words
async function life(context) {
  await log(); const page = await open(context, '/depth/life'); await wait(400); console.log('first:\n  ' + (await log()).join('\n  '));
  await page.click('#next'); await wait(400); console.log('another value for its parameter:\n  ' + (await log()).join('\n  '));
  await page.close(); await wait(600); console.log('the page is closed:\n  ' + (await log()).join('\n  '));
}
// ---- which steps of a handler does the user see?
async function steps(context) {
  for (const b of ['go', 'told']) { const page = await open(context, '/depth/steps'); await watch(page, '#text'); await page.click('#' + b); await wait(900); console.log(`${b}: ${(await page.evaluate(() => seen)).map(([t, x]) => `${t} ${x}`).join(' > ')}`); await page.close(); }
}
// ---- four clocks; the first one stops the server, so it comes last
async function clock(context, app, browser) {
  for (const kind of ['timers', 'invoke', 'periodic']) { const page = await open(context, `/depth/clock/${kind}`); await wait(1200); console.log(`${kind}: ${await page.textContent('#time')} ticks after about 1.3 s`); await page.close(); }
  const wasm = await context.newPage(); await wasm.goto(`${url}/depth-wasm/clock/threading`); await wasm.waitForSelector('#time'); await wait(1300); console.log(`threading in WebAssembly: ${await wasm.textContent('#time')} ticks`); await wasm.close();
  const other = await browser.newContext(), somebody = await open(other, '/depth/errors/bounded'); await somebody.click('#other'); await wait(100);
  let code = 'still running'; app.removeAllListeners('exit'); app.once('exit', (c, s) => { code = `gone (${c ?? s})`; });
  const page = await context.newPage(); await page.goto(`${url}/depth/clock/threading`).catch(() => { }); await wait(2500);
  await somebody.evaluate(() => document.getElementById('other').click()); await wait(300);
  console.log(`threading on the server: the process is ${code}; somebody else's counter stands at ${await somebody.textContent('#other')} after a second click`);
}
// ---- from customer 1 to customer 2 with a link
async function route(context) {
  for (const how of ['', '/set']) { await log(); const page = await context.newPage(); await page.goto(`${url}/spa/customers/1${how}`); await page.waitForFunction(() => document.getElementById('name')?.textContent === 'Ada'); await page.click('#two'); await wait(500); console.log(`${how || 'OnInitializedAsync only'}: the address says ${await page.evaluate(() => location.pathname)}, heading "${await page.textContent('#address')}", name "${await page.textContent('#name')}", ${(await log()).join(', ')}`); await page.close(); }
}
// ---- Action or EventCallback
async function callback(context) {
  for (const b of ['action', 'callback']) { await log(); const page = await open(context, '/depth/parent'); for (let i = 0; i < 3; i++) { await page.click('#' + b); await wait(60); } console.log(`${b}: the page shows ${await page.textContent('#count')}, the parent knows "${(await log()).at(-1)}"`); await page.close(); }
}
// ---- 50 visits to a page that listens to a singleton
async function stays(context) {
  const warm = await open(context, '/depth/stays/tidy'); await warm.close(); await wait(600);
  for (const kind of ['tidy', 'forgets']) {
    const before = +await get('/memory'), t = performance.now(); for (let i = 0; i < 5; i++) { const pages = await Promise.all(Array.from({ length: 10 }, () => open(context, `/depth/stays/${kind}`))); await Promise.all(pages.map(p => p.close())); }
    await wait(1000); await log(); const listeners = await get('/listeners?change=true'), after = +await get('/memory');
    console.log(`${kind}: after 50 visits ${listeners} still listen, ${((after - before) / 1048576).toFixed(1)} MB more; one new price wakes ${(await log()).length} components on closed pages`);
  }
}
// ---- one box fails
async function errors(context) {
  for (const kind of ['open', 'bounded']) { const page = await open(context, `/depth/errors/${kind}`); await page.click('#other'); await wait(80); await page.click('#fail'); await wait(300); await page.evaluate(() => document.getElementById('other').click()); await wait(300); console.log(`${kind}: the other button shows ${await page.textContent('#other')} after two clicks; ${await page.locator('#failed').count() ? await page.textContent('#failed') : 'no message in the page'}`); await page.close(); }
}

const jobs = { life, steps, route, callback, errors, stays, clock }, wanted = process.argv.slice(2).filter(a => !a.startsWith('--'));
withServer(async app => { const browser = await chromium.launch(); try { for (const j of wanted.length ? wanted : Object.keys(jobs)) { console.log(`== ${j}`); const context = await browser.newContext(); await jobs[j](context, app, browser); await context.close(); } } finally { await browser.close(); } }, '--retained', '0').catch(e => { console.error(e); process.exitCode = 1; });
