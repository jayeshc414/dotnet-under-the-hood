// See run.sh. What the page gets, what the console says, and what really happened.
const { chromium } = require('playwright');
const jobs = process.argv.slice(2), median = a => [...a].sort((x, y) => x - y)[a.length >> 1];
const api = 'https://api.lab';

(async () => {
  const browser = await chromium.launch({ args: ['--no-proxy-server', '--host-resolver-rules=MAP *.lab 10.77.0.2', `--ignore-certificate-errors-spki-list=${process.env.LAB_KEYS}`] });
  const open = async (from = 'https://shop.lab') => {
    const context = await browser.newContext(), page = await context.newPage(), said = [], seen = []; page.on('console', m => said.push(m.text()));
    const cdp = await context.newCDPSession(page); await cdp.send('Network.enable'); cdp.on('Network.responseReceivedExtraInfo', e => seen.push(e.statusCode));
    await page.goto(from + '/');
    const ask = (path, options = {}) => page.evaluate(async ([url, o]) => { if (o.form) { o.body = new FormData(); o.body.append('a', '1'); delete o.form; } const t = performance.now(); let got; try { const r = await fetch(url, o); got = `${r.status} ${(await r.text()).slice(0, 80)}`; } catch (e) { got = `${e.name}: ${e.message}`; } return { got, ms: performance.now() - t }; }, [api + path, options]);
    const count = async () => JSON.parse((await ask('/seen')).got.replace(/^200 /, '')); return { ask, count, said, seen, close: () => context.close() };
  };
  const json = { method: 'POST', headers: { 'content-type': 'application/json' }, body: '{"product":7}' }, token = { headers: { authorization: 'Bearer ada' } };

  // Which requests does the browser ask about first?
  if (jobs.includes('asked')) {
    const p = await open(); await p.count();
    for (const [name, path, o] of [['GET', '/orders/7', {}], ['GET with Accept: application/json', '/orders/7', { headers: { accept: 'application/json' } }], ['GET with a token', '/orders/7', token], ['GET with X-Trace', '/orders/7', { headers: { 'x-trace': '1' } }],
      ['POST, text/plain', '/orders', { method: 'POST', body: 'hello' }], ['POST, a form with a file', '/orders', { method: 'POST', form: true }], ['POST, application/json', '/orders', json], ['PUT', '/orders/7', { method: 'PUT' }], ['DELETE', '/orders/7', { method: 'DELETE' }]])
    { const r = await p.ask(path, o), { questions } = await p.count(); console.log(`${name.padEnd(36)} ${questions ? 'asks first' : 'at once   '}  ${r.got.slice(0, 30)}`); await new Promise(f => setTimeout(f, 5200)); }
    await p.close();
  }
  // What does it cost, and what does Access-Control-Max-Age change?
  if (jobs.includes('cost')) {
    const p = await open(); await p.ask('/orders/1'); await p.ask('/orders/1', token); await p.count(); const times = async (path, o, n, gap = 0) => { const t = []; for (let i = 0; i < n; i++) { t.push((await p.ask(path(i), o)).ms); if (gap) await new Promise(f => setTimeout(f, gap)); } return `${Math.round(median(t))} ms each (${t.map(Math.round).join(', ')}), ${(await p.count()).questions} questions before`; };
    console.log('the same address, plain:        ' + await times(() => '/orders/7', {}, 6)); console.log('the same address, with a token: ' + await times(() => '/orders/7', token, 6)); console.log('the same, every 6 seconds:      ' + await times(() => '/orders/7', token, 3, 6000)); console.log('six addresses, with a token:    ' + await times(i => '/orders/' + (20 + i), token, 6)); await p.close();
  }
  // What the browser says, and what it was.
  if (jobs.includes('errors')) for (const [name, path, o] of [['the API throws', '/boom', {}], ['no token', '/private', {}], ['an old token', '/private', { headers: { authorization: 'Bearer old' } }], ['a wrong address', '/ordres/7', {}], ['everything right', '/private', token]]) {
    const p = await open(); p.seen.length = 0; const r = await p.ask(path, o); await new Promise(f => setTimeout(f, 150)); console.log(`${name.padEnd(18)} the page gets: ${r.got.padEnd(32)} really: ${p.seen.join(', ')}\n${''.padEnd(19)}${p.said.map(t => t.replace(/https:\/\/(api|shop)\.lab(\/\w+)*(\/\d+)?/g, m => m)).join('\n' + ''.padEnd(19)) || '(console: nothing)'}`); await p.close();
  }
  // A page of somebody else sends an order.
  if (jobs.includes('arrives')) {
    const p = await open('https://evil.lab'), q = await open(); const before = (await q.count()).orders; const plain = await p.ask('/orders', { method: 'POST', body: 'hello' }), middle = (await q.count()).orders, asJson = await p.ask('/orders', json), after = (await q.count()).orders;
    console.log(`evil.lab, POST as text/plain: the page gets "${plain.got}", new orders at the API: ${middle - before}\nevil.lab, POST as JSON:       the page gets "${asJson.got}", new orders at the API: ${after - middle}\n   ${p.said.join('\n   ')}`); await p.close(); await q.close();
  }
  await browser.close();
})().catch(e => { console.error(String(e.stack).slice(0, 700)); process.exit(1); });
