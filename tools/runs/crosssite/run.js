// Runs behind the scenario "Signing in works on my computer": node run.js places|cors|blocked|attack
// Starts the API in this folder and maps all host names of the scenario to this computer, inside the browser only.
const { spawn, execFileSync } = require('child_process');
const http = require('http'), net = require('net'), path = require('path');
const { chromium } = require('playwright');
const wait = ms => new Promise(r => setTimeout(r, ms));
const local = ['http://localhost:5173', 'http://localhost:5080'], production = ['https://portal.example:8443', 'https://api.orders-cloud.example:8443'];
const azure = ['https://portal-web.azurewebsites.net:8443', 'https://portal-api.azurewebsites.net:8443'], sameSite = ['https://portal.example:8443', 'https://api.portal.example:8443'], sameHost = ['https://portal.example:8443', 'https://portal.example:8443'];

async function withServer(options, work) {
  const app = spawn('dotnet', ['crosssite.dll', ...options], { cwd: path.join(__dirname, 'publish'), stdio: ['ignore', 'pipe', 'pipe'] }), said = [], gone = () => app.exitCode !== null || app.signalCode !== null;
  for (const s of [app.stdout, app.stderr]) s.on('data', d => said.push(String(d)));
  try {
    for (let i = 0; i < 100 && !said.join('').includes('Application started'); i++) { if (gone()) throw new Error(said.join('')); await wait(100); }
    return await work(said);
  } finally { if (!gone()) { app.kill(); await new Promise(r => app.once('exit', r)); } }
}
/** A proxy that connects every host name to this computer, so nothing leaves it. */
const everythingIsHere = http.createServer((_, s) => s.writeHead(502).end()).on('connect', (q, client) => {
  const here = net.connect(+q.url.split(':')[1], '127.0.0.1', () => { client.write('HTTP/1.1 200 OK\r\n\r\n'); here.pipe(client); client.pipe(here); });
  here.on('error', () => client.destroy()); client.on('error', () => here.destroy());
});
/** A browser in which every name is this computer. */
async function withBrowser(work) {
  const browser = await chromium.launch({ proxy: { server: `http://127.0.0.1:${everythingIsHere.address().port}`, bypass: 'localhost' } });
  try { return await work(await browser.newContext({ ignoreHTTPSErrors: true })); } finally { await browser.close(); }
}
/** Signs in from the page and asks who is there, with everything that the browser's tools would show. `strict` blocks cookies of other sites, as Safari does. */
async function signIn(context, [page, api], { credentials = 'include', strict = false } = {}) {
  const p = await context.newPage(), cdp = await context.newCDPSession(p), notes = [], console_ = []; await cdp.send('Network.enable');
  if (strict) await cdp.send('Network.setCookieControls', { enableThirdPartyCookieRestriction: true, disableThirdPartyCookieMetadata: true, disableThirdPartyCookieHeuristics: true });
  cdp.on('Network.responseReceivedExtraInfo', e => { const c = Object.entries(e.headers).find(([k]) => k.toLowerCase() === 'set-cookie'); if (c) notes.push(`set-cookie: ${c[1].replace(/=CfDJ[^;]*/, '=CfDJ8…')}${e.blockedCookies.length ? `   blocked: ${e.blockedCookies.map(b => b.blockedReasons).join()}` : ''}`); });
  cdp.on('Network.requestWillBeSentExtraInfo', e => { if (e.associatedCookies.length || /\/api\/me/.test(e.headers[':path'] ?? '')) notes.push(`${e.headers[':path'] ?? ''} cookies sent: ${e.associatedCookies.filter(c => !c.blockedReasons.length).length}, kept back: ${e.associatedCookies.filter(c => c.blockedReasons.length).map(c => c.blockedReasons).join() || 0}`); });
  p.on('console', m => console_.push(m.text()));
  await p.goto(page);
  const result = await p.evaluate(async ([api, credentials]) => {
    const call = async (path, options) => { try { const r = await fetch(api + path, { credentials, ...options }); return `${r.status} ${await r.text()}`; } catch (e) { return `${e.name}: ${e.message}`; } };
    return { login: await call('/api/login', { method: 'POST', headers: { 'content-type': 'application/json' }, body: '{"name":"Ada"}' }), me: await call('/api/me') };
  }, [api, credentials]);
  await wait(100); await p.close(); return { ...result, notes, console: console_ };
}
const show = (name, r) => console.log(`${name}\n   login ${r.login}\n   me    ${r.me || '(empty)'}\n   ${[...new Set([...r.notes, ...r.console])].join('\n   ')}`);

// ---- the same app at five addresses
async function places() {
  await withServer(['--cookie', 'lax', '--cors', 'listed'], async () => { for (const [name, where] of Object.entries({ 'localhost, two ports': local, 'two sites': production, 'two apps on azurewebsites.net': azure, 'api. in front of the same domain': sameSite, 'one address': sameHost })) await withBrowser(async c => show(`${name}: ${where.join(' > ')}`, await signIn(c, where))); });
}
// ---- the rules of CORS, one after the other
async function cors() {
  for (const [rule, credentials] of [['none', 'include'], ['any', 'include'], ['both', 'include'], ['listed', 'same-origin'], ['listed', 'include']]) await withServer(['--cookie', 'none', '--cors', rule], async () => { await withBrowser(async c => show(`--cors ${rule}, fetch with credentials: '${credentials}'`, await signIn(c, production, { credentials }))); }).catch(e => console.log(`--cors ${rule}: the server doesn't start: ${e.message.split('\n').find(l => l.includes('Exception:'))?.trim() ?? e.message}`));
}
// ---- SameSite=None, in a browser that keeps other sites' cookies and in one that doesn't
async function blocked() {
  for (const [name, options, where] of [['SameSite=None', ['--cookie', 'none'], production], ['SameSite=None; Partitioned', ['--cookie', 'none', '--partitioned', 'yes'], production], ['SameSite=Lax, api.portal.example', ['--cookie', 'lax'], sameSite], ['SameSite=Lax, one address', ['--cookie', 'lax'], sameHost]])
    await withServer([...options, '--cors', 'listed'], async () => { for (const strict of [false, true]) await withBrowser(async c => { const r = await signIn(c, where, { strict }); console.log(`${name}, other sites' cookies ${strict ? 'blocked' : 'allowed'}: login ${r.login.slice(0, 3)}, me ${r.me.slice(0, 40) || '401'}   ${r.notes.filter(n => /blocked|kept back: [^0]/.test(n)).join(' | ')}`); }); });
}
// ---- a page of somebody else, while Ada is signed in
async function attack() {
  for (const [name, options, where] of [['any origin with cookies', ['--cookie', 'none', '--cors', 'everyone'], production], ['listed origins, SameSite=None', ['--cookie', 'none', '--cors', 'listed'], production], ['same site, SameSite=Lax', ['--cookie', 'lax', '--cors', 'listed'], sameSite]])
    await withServer(options, async () => withBrowser(async c => {
      await signIn(c, where); const p = await c.newPage(); await p.goto('https://win-a-kettle.example:8443');
      const read = await p.evaluate(async api => { try { return await (await fetch(api + '/api/orders', { credentials: 'include' })).text(); } catch (e) { return e.message; } }, where[1]);
      await p.evaluate(api => { const f = document.createElement('form'); f.method = 'post'; f.action = api + '/api/address'; document.body.append(f); f.submit(); }, where[1]); await wait(400);
      const q = await c.newPage(); await q.goto(where[1] + '/api/address'); console.log(`${name}: the other page reads "${read || '(empty, 401)'}"; address ${await q.textContent('body')}`);
    }));
}

const jobs = { places, cors, blocked, attack };
(async () => { if (!process.argv.includes('--no-publish')) execFileSync('dotnet', ['publish', '-c', 'Release', '-o', 'publish', '-v', 'q', '--nologo'], { cwd: __dirname, stdio: ['ignore', 'inherit', 'inherit'] }); await new Promise(r => everythingIsHere.listen(0, '127.0.0.1', r)); const names = process.argv.slice(2).filter(a => !a.startsWith('--')); for (const n of names.length ? names : Object.keys(jobs)) { console.log(`== ${n}`); await jobs[n](); } everythingIsHere.closeAllConnections(); everythingIsHere.close(); })().catch(e => { console.error(e); process.exit(1); });
