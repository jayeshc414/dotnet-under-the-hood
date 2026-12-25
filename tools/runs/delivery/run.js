// Runs behind "Bundles, compression and caching": node run.js sizes|zip|headers|first|again|far|stale|deploy|blazor|portal
const { spawn, execFileSync } = require('child_process');
const fs = require('fs'), http = require('http'), path = require('path'), zlib = require('zlib');
const { chromium } = require('playwright');
const { slowly } = require('../browser/lib');
const here = (...p) => path.join(__dirname, ...p), wait = ms => new Promise(r => setTimeout(r, ms)), kb = n => `${(n / 1024).toFixed(1)} KB`, port = 8094, url = `http://localhost:${port}`;

/** 24 small pictures, as a shop page has them. */
function icons() {
  fs.mkdirSync(here('src/icons'), { recursive: true });
  for (let i = 0; i < 24; i++) fs.writeFileSync(here(`src/icons/${i}.svg`), `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 90 60">${Array.from({ length: 40 }, (_, k) => `<circle cx="${(i * 7 + k * 13) % 90}" cy="${(i * 5 + k * 11) % 60}" r="${2 + (i + k) % 5}" fill="hsl(${(i * 15 + k * 3) % 360} 40% 60%)"/>`).join('')}</svg>`);
}
/** Runs dotnet, and shows what it said if that goes wrong. */
function dotnet(...args) { try { execFileSync('dotnet', [...args, '-v', 'q', '--nologo'], { cwd: __dirname, encoding: 'utf8', stdio: 'pipe' }); } catch (e) { throw new Error(`dotnet ${args[0]}: ${e.stdout}`); } }
/** Builds the page into dist/`name`: with one bundle or a split one, and with a version in its texts. */
async function build(name, pages, version) {
  const { build } = await import(require.resolve('vite').replace(/index\.c?js$/, 'dist/node/index.js').replace(/dist\/node\/dist\/node/, 'dist/node'));
  await build({ root: __dirname, configFile: false, logLevel: 'error', base: './', define: { VERSION: JSON.stringify(version) }, resolve: { alias: { '#pages': here('src', `${pages}.tsx`) }, preserveSymlinks: true }, build: { outDir: here('dist', name), emptyOutDir: true, modulePreload: { polyfill: false }, assetsInlineLimit: 0 } });
}
async function prepare() {
  icons();
  await build('one', 'one', '1'); await build('split', 'split', '1'); await build('next', 'split', '2');
  fs.rmSync(here('server/wwwroot'), { recursive: true, force: true });
  for (const n of ['one', 'split']) fs.cpSync(here('dist', n), here('server/wwwroot', n), { recursive: true });
  fs.cpSync(here('dist/split/index.html'), here('server/wwwroot/index.html')); // for deep links such as /orders/5
  dotnet('publish', 'server', '-c', 'Release', '-o', 'publish');
}
async function serve(options, work) {
  const app = spawn('dotnet', ['server.dll', '--urls', url, ...options], { cwd: here('publish'), stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((resolve, reject) => { app.stdout.on('data', d => String(d).includes('Now listening') && resolve()); app.on('exit', c => reject(new Error(`the server stopped with ${c}`))); });
  try { return await work(); } finally { app.removeAllListeners('exit'); app.kill(); await new Promise(r => app.on('exit', r)); }
}
const files = dir => fs.readdirSync(here(dir), { recursive: true }).map(String).filter(f => /\.(js|html)$/.test(f));

// ---- the files of both builds
async function sizes() {
  for (const n of ['one', 'split']) for (const f of files(`dist/${n}`)) { const b = fs.readFileSync(here('dist', n, f)); console.log(`${n.padEnd(6)} ${f.padEnd(34)} ${kb(b.length).padStart(9)}   gzip ${kb(zlib.gzipSync(b, { level: 9 }).length).padStart(8)}   Brotli ${kb(zlib.brotliCompressSync(b).length).padStart(8)}`); }
}
// ---- what the server says about its files
async function headers() {
  const js = files('dist/split').find(f => /index.*js$/.test(f)), svg = 'assets/' + fs.readdirSync(here('dist/split/assets')).find(f => /svg$/.test(f));
  for (const mode of ['plain', 'assets', 'lasting']) await serve(['--mode', mode], async () => { for (const f of ['split/index.html', `split/${js}`, `split/${svg}`, 'orders/5', 'assets/old.js']) { const r = await fetch(`${url}/${f}`, { headers: { 'accept-encoding': 'br, gzip' } }); console.log(`${mode.padEnd(8)} ${f.padEnd(34)} ${r.status} ${['cache-control', 'content-encoding', 'etag', 'last-modified'].map(h => `${h}: ${(r.headers.get(h) ?? '–').slice(0, 34)}`).join(', ')}`); } });
}
async function open(context, base, name, rate = 4) { const page = await context.newPage(), asked = []; page.on('response', async r => { if (!r.url().startsWith('data:')) asked.push(`${r.url().split('/').pop() || '/'} ${r.fromServiceWorker() ? 'sw' : r.status()}`); }); const cdp = await context.newCDPSession(page); await cdp.send('Emulation.setCPUThrottlingRate', { rate }); await page.goto(`${base}/${name}/index.html`, { waitUntil: 'commit' }); await page.waitForSelector('#ready'); const t = await page.evaluate(() => Math.round(performance.getEntriesByName('first-contentful-paint')[0]?.startTime ?? performance.now())); await wait(200); return { page, asked, t }; }
// ---- the first visit of a phone with 4 Mbit/s and a round trip of 150 ms
async function first(browser) {
  for (const [mode, name] of [['plain', 'one'], ['assets', 'one'], ['assets', 'split']]) await serve(['--mode', mode], async () => {
    const line = await slowly(port, { rtt: 150, mbit: 4 }), context = await browser.newContext(), { page, t } = await open(context, `http://localhost:${line.port}`, name), bytes = line.bytes.down;
    const start = await page.evaluate(() => performance.now()); await page.click('#statistics'); await page.waitForSelector('#chart'); await wait(100); const end = await page.evaluate(() => performance.now());
    console.log(`${mode === 'plain' ? 'as it is' : 'Brotli'}, ${name}: the start page after ${t} ms with ${kb(bytes)}; the statistics ${Math.round(end - start - 100)} ms after the click, ${kb(line.bytes.down - bytes)} more`); await context.close(); line.close();
  });
}
// ---- the second visit, over a new connection
async function again(browser) {
  // Without a rule the browser takes a tenth of a file's age as its lifetime. Brand-new files: that time is over at once, and it asks.
  for (const f of fs.readdirSync(here('publish/wwwroot'), { recursive: true })) fs.utimesSync(here('publish/wwwroot', String(f)), new Date(), new Date());
  for (const mode of ['plain', 'assets', 'lasting']) await serve(['--mode', mode], async () => {
    const line = await slowly(port, { rtt: 150, mbit: 4 }), context = await browser.newContext(), base = `http://localhost:${line.port}`, out = [];
    for (const visit of ['first', 'second']) {
      line.cut(); await wait(50); line.mend(); const before = line.bytes.down, { page } = await open(context, base, 'split'); await page.waitForFunction(() => [...document.images].every(i => i.complete)); await wait(100);
      const r = await page.evaluate(() => { const all = [...performance.getEntriesByType('navigation'), ...performance.getEntriesByType('resource')]; return { n: all.length, net: all.filter(e => e.transferSize > 0).length, end: Math.round(Math.max(...all.map(e => e.responseEnd))) }; });
      out.push(`${visit}: ${r.end} ms, ${r.net} of ${r.n} files asked for, ${kb(line.bytes.down - before)}`); await page.close();
    }
    console.log(`${mode.padEnd(8)} ${out.join('   ')}`); await context.close(); line.close();
  });
}
// ---- the same files from the other end of the world, and from a server nearby
async function far(browser) {
  for (const [where, rtt, mbit] of [['far away', 250, 20], ['far away, a line five times as fast', 250, 100], ['nearby', 20, 20]]) await serve(['--mode', 'lasting'], async () => {
    const line = await slowly(port, { rtt, mbit }), context = await browser.newContext(), out = [];
    for (let i = 0; i < 3; i++) { const own = await browser.newContext(); line.cut(); await wait(50); line.mend(); const { page, t } = await open(own, `http://localhost:${line.port}`, 'split', 1); await page.waitForFunction(() => [...document.images].every(i => i.complete)); out.push(`${t} / ${await page.evaluate(() => Math.round(Math.max(...performance.getEntriesByType('resource').map(e => e.responseEnd))))} ms`); await own.close(); }
    console.log(`${where}: something to see / complete: ${out.join(', ')}`); await context.close(); line.close();
  });
}
// ---- no word about caching, and always the same name: the browser guesses
async function stale(browser) {
  const root = here('dist/stale'), context = await browser.newContext(), month = new Date(Date.now() - 30 * 864e5); fs.mkdirSync(root, { recursive: true });
  const put = (n, when) => { fs.writeFileSync(path.join(root, 'index.html'), '<!doctype html><title>x</title><link rel="icon" href="data:,"><p id="v"></p><script src="site.js"></script>'); fs.writeFileSync(path.join(root, 'site.js'), `document.getElementById('v').textContent='version ${n}'`); for (const f of ['index.html', 'site.js']) fs.utimesSync(path.join(root, f), when, when); };
  await serve(['--mode', 'plain', '--webroot', root], async () => {
    const visit = async (name, act = p => p.goto(`${url}/index.html`)) => { const page = await context.newPage(); if (act.length > 1) await page.goto(`${url}/index.html`); await act(page, 1); await wait(150); const net = await page.evaluate(() => [...performance.getEntriesByType('navigation'), ...performance.getEntriesByType('resource')].filter(e => e.transferSize > 0).length); console.log(`${name}: "${await page.textContent('#v')}", ${net} of 2 files asked for`); await page.close(); };
    put(1, month); await visit('first visit, the files are a month old'); put(2, new Date()); await visit('a new version is live'); await visit('F5', (p, _) => p.reload()); await visit('Ctrl+F5', async (p, _) => { const c = await context.newCDPSession(p); await Promise.all([p.waitForEvent('load'), c.send('Page.reload', { ignoreCache: true })]); });
  });
}
// ---- a new version goes live while people are on the page
async function deploy(browser) {
  const context = await browser.newContext(), said = [], old = here('dist/split'), next = here('dist/next'); let page;
  const listen = p => { p.on('console', m => m.type() === 'error' && said.push(m.text())); p.on('pageerror', e => said.push(e.message)); };
  await serve(['--mode', 'plain', '--webroot', old], async () => { page = await context.newPage(); listen(page); await page.goto(`${url}/index.html`); console.log('before:', await page.textContent('#ready'), files('dist/split').join(' ')); });
  await serve(['--mode', 'plain', '--webroot', next], async () => {
    console.log('after: ', files('dist/next').join(' '));
    await page.click('#statistics'); await wait(700); console.log(`the open tab: ${await page.textContent('#root')} | ${said.splice(0).join(' | ')}`);
    // the same with a page that knows this case: it reloads itself once
    const wise = await context.newPage(); listen(wise); let first = true; await wise.route('**/index.html*', r => first ? (first = false, r.fulfill({ path: path.join(old, 'index.html') })) : r.continue()); await wise.route('**/index-*.js', r => { const f = path.join(old, 'assets', path.basename(new URL(r.request().url()).pathname)); return fs.existsSync(f) ? r.fulfill({ path: f, contentType: 'text/javascript' }) : r.continue(); });
    await wise.goto(`${url}/index.html?wise`); await wise.click('#statistics'); await wait(900); console.log(`a tab that reloads itself: ${await wise.textContent('#ready')} | ${said.splice(0).join(' | ')}`);
    // somebody whose browser still has the old index.html
    const stale = await context.newPage(); listen(stale); await stale.route('**/index.html', r => r.fulfill({ path: path.join(old, 'index.html') })); await stale.goto(`${url}/index.html`); await wait(500);
    const js = files('dist/split').find(f => /index.*js$/.test(f)), r = await fetch(`${url}/${js}`); console.log(`an old index.html: the page is "${await stale.textContent('#root')}" | ${said.splice(0).join(' | ')}\n  GET /${js}: ${r.status} ${r.headers.get('content-type')}, ${(await r.text()).slice(0, 15)}`);
  });
  await context.close();
}
// ---- what compressing costs, and what it brings for which kind of file
async function zip(browser) {
  const js = fs.readFileSync(here('dist/one', files('dist/one').find(f => /js$/.test(f)))), json = Buffer.from(JSON.stringify(Array.from({ length: 5000 }, (_, i) => ({ id: i, customer: `Customer ${i % 300}`, city: ['Berlin', 'Pune', 'Lyon'][i % 3], total: i * 37 % 990 / 10, paid: i % 4 > 0 }))));
  const page = await browser.newPage(); await page.setContent('<canvas width=1200 height=800>'); const noise = Buffer.from((await page.evaluate(() => { const c = document.querySelector('canvas'), x = c.getContext('2d'); for (let i = 0; i < 9000; i++) { x.fillStyle = `hsl(${i * 7 % 360} 50% ${30 + i % 50}%)`; x.fillRect(i * 131 % 1200, i * 71 % 800, 40, 25); } return c.toDataURL('image/jpeg', .8); })).split(',')[1], 'base64'); await page.close();
  for (const [n, b] of [['JavaScript', js], ['JSON', json], ['a JPEG', noise]]) { const out = []; for (const [k, f] of [['gzip 6', () => zlib.gzipSync(b, { level: 6 })], ['Brotli 1', () => zlib.brotliCompressSync(b, { params: { [zlib.constants.BROTLI_PARAM_QUALITY]: 1 } })], ['Brotli 5', () => zlib.brotliCompressSync(b, { params: { [zlib.constants.BROTLI_PARAM_QUALITY]: 5 } })], ['Brotli 11', () => zlib.brotliCompressSync(b)]]) { f(); const t = performance.now(), r = f(); out.push(`${k} ${kb(r.length)} in ${(performance.now() - t).toFixed(1)} ms`); } console.log(`${n} ${kb(b.length)}: ${out.join(', ')}`); }
}

// ---- a Blazor WebAssembly app, published in five ways and opened by a phone. Relinking and AOT need: dotnet workload install wasm-tools
const ways = { untrimmed: ['-p:WasmBuildNative=false', '-p:PublishTrimmed=false'], trimmed: ['-p:WasmBuildNative=false'], relinked: [], invariant: ['-p:InvariantGlobalization=true'], aot: ['-p:RunAOTCompilation=true'] };
/** With --only=trimmed only that one; may be given several times. */
const chosen = () => Object.keys(ways).filter(w => !process.argv.some(a => a.startsWith('--only=')) || process.argv.includes(`--only=${w}`));
function publishBlazor() {
  for (const name of chosen()) {
    const options = ways[name];
    const from = here('dist/blazor', name), start = Date.now(); fs.rmSync(from, { recursive: true, force: true }); fs.cpSync(here('blazor'), path.join(from, 'src'), { recursive: true, filter: f => !/\/(bin|obj)$/.test(f) });
    dotnet('publish', path.join(from, 'src'), '-c', 'Release', '-o', path.join(from, 'out'), ...options); console.log(`published ${name} in ${Math.round((Date.now() - start) / 1000)} s`);
  }
}
/** Serves a folder: with the files that publishing compressed (br, gz), or as they are (raw), which is what a host does that knows nothing about them. */
function host(root, how = 'br') {
  const types = { html: 'text/html', js: 'text/javascript', wasm: 'application/wasm', json: 'application/json', dat: 'application/octet-stream' };
  const server = http.createServer((q, r) => {
    const name = new URL(q.url, 'http://x').pathname, file = path.join(root, name === '/' ? 'index.html' : name); if (!fs.existsSync(file)) { r.writeHead(404).end(); return; }
    const packed = how !== 'raw' && fs.existsSync(`${file}.${how}`), body = fs.readFileSync(packed ? `${file}.${how}` : file); r.writeHead(200, { 'content-type': types[file.split('.').pop()] ?? 'text/plain', 'cache-control': /\.[a-z0-9]{10}\./.test(name) ? 'max-age=31536000, immutable' : 'no-cache', 'content-length': body.length, ...(packed && { 'content-encoding': how === 'br' ? 'br' : 'gzip' }) }); r.end(body);
  });
  return new Promise(ok => server.listen(8093, () => ok(server)));
}
async function blazor(browser) {
  if (!process.argv.includes('--no-build')) publishBlazor();
  for (const how of (process.argv.find(a => a.startsWith('--host=')) ?? '--host=br').slice(7).split(',')) for (const name of chosen()) {
    const root = here('dist/blazor', name, 'out/wwwroot'), server = await host(root, how), line = await slowly(8093, { rtt: 150, mbit: 4 }), context = await browser.newContext(), out = [];
    for (const visit of ['first', 'second']) {
      line.cut(); await wait(50); line.mend(); const before = line.bytes.down, page = await context.newPage(); page.on('pageerror', e => console.log(e.message)); const cdp = await context.newCDPSession(page); await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 });
      const start = Date.now(); await page.goto(`http://localhost:${line.port}/`, { waitUntil: 'commit' }); await page.waitForSelector('#ready', { timeout: 90000 }); const t = Date.now() - start, n = await page.evaluate(() => performance.getEntriesByType('resource').filter(e => e.transferSize > 0).length + 1);
      out.push(`${visit} visit ${(t / 1000).toFixed(1)} s, ${n} files, ${kb(line.bytes.down - before)}`);
      if (visit === 'second') { const tours = []; for (let i = 0; i < 3; i++) { await page.click('#plan'); await page.waitForFunction(old => document.querySelector('#tour').textContent !== old, tours.at(-1) ?? ''); tours.push(await page.textContent('#tour')); } out.push(`the tour: ${tours.join(' | ')}`); }
      await page.close();
    }
    const all = fs.readdirSync(path.join(root, '_framework')).filter(f => /\.(wasm|js|dat)$/.test(f)).map(f => fs.statSync(path.join(root, '_framework', f)).size);
    console.log(`${how} ${name.padEnd(10)} ${all.length} files, ${kb(all.reduce((a, b) => a + b))} on the disk; ${out.join('; ')}`); await context.close(); line.close(); server.closeAllConnections(); server.close();
  }
}

// ---- the scenario "eight seconds": a customer portal with an Excel export, as it was deployed and after each repair
async function portal(browser) {
  if (!process.argv.includes('--no-build')) for (const lazy of ['false', 'true']) { const src = here('dist/portal', `src-${lazy}`); fs.rmSync(src, { recursive: true, force: true }); fs.cpSync(here('portal'), src, { recursive: true, filter: f => !/\/(bin|obj)$/.test(f) }); dotnet('publish', path.join(src, 'app'), '-c', 'Release', '-o', here('dist/portal', lazy === 'true' ? 'lazy' : 'eager'), `-p:Lazy=${lazy}`); }
  for (const [name, folder, how] of [['as deployed', 'eager', 'raw'], ['Brotli', 'eager', 'br'], ['and the export on demand', 'lazy', 'br']]) {
    const root = here('dist/portal', folder, 'wwwroot'), server = await host(root, how), line = await slowly(8093, { rtt: 150, mbit: 4 }), context = await browser.newContext(), out = [];
    for (const visit of ['first', 'second']) {
      line.cut(); await wait(50); line.mend(); const before = line.bytes.down, page = await context.newPage(); page.on('pageerror', e => console.log(e.message)); const cdp = await context.newCDPSession(page); await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 });
      const start = Date.now(); await page.goto(`http://localhost:${line.port}/`, { waitUntil: 'commit' }); await page.waitForSelector('#ready', { timeout: 90000 }); out.push(`${visit} visit ${((Date.now() - start) / 1000).toFixed(1)} s, ${kb(line.bytes.down - before)}`);
      if (visit === 'first') {
        const list = await page.evaluate(() => performance.getEntriesByType('resource').map(e => ({ name: e.name.split('/').pop().replace(/\.[a-z0-9]{10}\./, '.'), kb: Math.round(e.transferSize / 1024), at: Math.round(e.startTime), end: Math.round(e.responseEnd) })).sort((a, b) => b.kb - a.kb)); console.log(`${name}: ${list.length} files, last one after ${Math.max(...list.map(l => l.end))} ms; ${list.slice(0, 8).map(l => `${l.name} ${l.kb}`).join(', ')}`);
        const more = line.bytes.down, t = Date.now(); await page.click('#to-export'); await page.waitForSelector('#export', { timeout: 60000 }); out.push(`the export page ${((Date.now() - t) / 1000).toFixed(1)} s, ${kb(line.bytes.down - more)}`); await page.click('#make'); await page.waitForFunction(() => document.querySelector('#file').textContent.includes('bytes'), null, { timeout: 60000 }); out.push(await page.textContent('#file'));
      }
      await page.close();
    }
    console.log(`  ${out.join('; ')}`); await context.close(); line.close(); server.closeAllConnections(); server.close();
  }
}

const jobs = { sizes, zip, headers, first, again, far, stale, deploy, blazor, portal }, wanted = process.argv.slice(2).filter(a => !a.startsWith('--'));
(async () => { if (!process.argv.includes('--no-build') && !['blazor', 'portal'].includes(wanted.join())) await prepare(); const browser = await chromium.launch(); try { for (const j of wanted.length ? wanted : Object.keys(jobs).filter(j => j !== 'blazor' && j !== 'portal')) { console.log(`== ${j}`); await jobs[j](browser); } } finally { await browser.close(); } })().catch(e => { console.error(e); process.exit(1); });
