// Runs behind the lesson "JavaScript for C# developers": node language.js longid|numbers|equality|closures|this|sort|dates|copy|fetch|modules
const { withPage } = require('./lib');
const http = require('http'), fs = require('fs'), os = require('os'), path = require('path');
const inPage = (f, arg) => withPage('<!doctype html><title>t</title><button id="b">x</button>', page => page.evaluate(f, arg));

// ---- a 64-bit id on its way through JSON
async function longid() {
  console.log(await inPage(() => {
    const text = '{"id":9007199254740993,"total":84.10}';
    const order = JSON.parse(text);
    return `the text: ${text}\norder.id: ${order.id}\nback again: ${JSON.stringify(order)}\nNumber.MAX_SAFE_INTEGER: ${Number.MAX_SAFE_INTEGER}\n9007199254740992 === 9007199254740993: ${9007199254740992 === Number('9007199254740993')}\n0.1 + 0.2: ${0.1 + 0.2}\n84.10 * 3: ${84.10 * 3}\n1.005 * 100: ${1.005 * 100}`;
  }));
}

// ---- ids made of a tenant number and a running number: 901 x 10,000,000,000,000 + n
async function numbers() {
  console.log(await inPage(() => {
    const out = [];
    for (const tenant of [900, 901]) out.push(`tenant ${tenant}: ` + [1, 2, 3, 4, 5, 6, 7, 8].map(n => { const text = `${tenant}000000000000${n}`; const id = String(JSON.parse(`{"id":${text}}`).id); return `${n} -> ${id === text ? 'same' : id.slice(-3)}`; }).join(', '));
    const show = v => typeof v === 'string' ? `'${v}'` : Array.isArray(v) ? '[' + v.map(String).join(', ') + ']' : String(v);
    for (const code of ['7 / 2', '0.1 + 0.2', '84.10 * 3', "'5' * 2", "'5' + 2", "parseInt('12px')", "Number('12px')", "Number('')", "['10', '10', '10'].map(parseInt)", "['10', '10', '10'].map(Number)", '9007199254740993n + 1n', 'typeof NaN', '(0.1 + 0.2).toFixed(2)', '1 / 0']) out.push(`${code}  is  ${show(eval(code))}`);
    return out.join('\n');
  }));
}

async function equality() {
  console.log(await inPage(() => {
    const show = v => typeof v === 'string' ? `'${v}'` : Array.isArray(v) ? '[' + v + ']' : Number.isNaN(v) ? 'NaN' : typeof v === 'object' && v ? '{…}' : String(v);
    const pairs = [[1, '1'], [0, ''], [null, undefined], [null, 0], [false, []], [NaN, NaN], [{ id: 1 }, { id: 1 }]];
    const lines = pairs.map(([a, b]) => `${show(a)} and ${show(b)}:  ==  ${a == b}   ===  ${a === b}`);
    lines.push('falsy: ' + [0, '', null, undefined, NaN, false, '0', [], {}, 'false'].filter(v => !v).map(show).join(', '));
    lines.push('truthy: ' + [0, '', null, undefined, NaN, false, '0', [], {}, 'false'].filter(v => v).map(show).join(', '));
    const quantity = 0; lines.push(`quantity 0:  quantity || 1  is ${quantity || 1},  quantity ?? 1  is ${quantity ?? 1}`);
    return lines.join('\n');
  }));
}

async function closures() {
  console.log(await inPage(async () => {
    const run = f => { const out = []; f(out); return new Promise(r => setTimeout(() => r(out.join(', ')), 30)); };
    const a = await run(out => { for (var i = 0; i < 3; i++) setTimeout(() => out.push(i), 0); });
    const b = await run(out => { for (let i = 0; i < 3; i++) setTimeout(() => out.push(i), 0); });
    return `var: ${a}\nlet: ${b}`;
  }));
}

async function lostThis() {
  console.log(await inPage(async () => {
    const out = [];
    class Cart { items = 0; add() { this.items++; return this.items; } addArrow = () => { this.items++; return this.items; }; }
    const cart = new Cart(); const attempt = (name, f) => { try { out.push(`${name}: ${f()}`); } catch (e) { out.push(`${name}: ${e.name}: ${e.message}`); } };
    attempt('cart.add()', () => cart.add());
    const add = cart.add; attempt('const add = cart.add; add()', () => add());
    attempt('[1].map(cart.add)', () => [1].map(cart.add));
    attempt('cart.add.bind(cart)', () => cart.add.bind(cart)());
    attempt('an arrow function in the class', () => { const f = cart.addArrow; return f(); });
    b.onclick = cart.add; b.click(); out.push(`as a click handler: the button got items = ${b.items}, the cart has ${cart.items}`);
    b.onclick = () => cart.add(); b.click(); out.push(`() => cart.add(): the cart has ${cart.items}`);
    // the steps of the simulation, with a new cart
    const c = new Cart(); const button = document.createElement('button'); const seen = [`cart.add(): ${c.add()}`];
    button.onclick = c.add; button.click(); seen.push(`onclick = cart.add: button.items ${button.items}, cart.items ${c.items}`);
    try { const f = c.add; f(); } catch (e) { seen.push(`f(): ${e.name}, cart.items ${c.items}`); }
    button.onclick = () => c.add(); button.click(); seen.push(`onclick = () => cart.add(): cart.items ${c.items}`);
    out.push('--', ...seen);
    return out.join('\n');
  }));
}

async function sort() {
  console.log(await inPage(() => {
    const prices = [40, 3, 100, 25]; const copy = prices.toSorted((a, b) => a - b); const before = prices.join(); prices.sort();
    return `[40, 3, 100, 25].sort(): ${prices}\ntoSorted((a, b) => a - b): ${copy}\nthe array before sort(): ${before}, after: ${prices}\nmap(parseInt) of ['10','10','10']: ${['10', '10', '10'].map(parseInt)}`;
  }));
}

// ---- the same date text in three places
async function dates() {
  const { chromium } = require('playwright'); const browser = await chromium.launch();
  for (const timezoneId of ['America/New_York', 'Europe/London', 'Asia/Kolkata']) {
    const page = await (await browser.newContext({ timezoneId, locale: 'en-GB' })).newPage();
    console.log(timezoneId.padEnd(18), await page.evaluate(() => {
      const f = d => d.toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });
      const picked = new Date(2026, 11, 24);
      return `new Date('2026-12-24') shows ${f(new Date('2026-12-24'))} | new Date('2026-12-24T00:00') shows ${f(new Date('2026-12-24T00:00'))} | midnight of the 24th there, toISOString(): ${picked.toISOString()}` + (typeof Temporal === 'undefined' ? ' | no Temporal' : ` | Temporal.PlainDate: ${Temporal.PlainDate.from('2026-12-24')}`);
    }));
  }
  console.log('Chromium', browser.version()); await browser.close();
}

async function copy() {
  console.log(await inPage(() => {
    const order = { id: 1, lines: [{ sku: 'kettle', qty: 1 }] };
    const spread = { ...order, id: 2 }; spread.lines[0].qty = 5;
    const first = order.lines[0].qty; order.lines[0].qty = 1; const deep = structuredClone(order); deep.lines[0].qty = 9;
    return `after changing the copy made with {...order}: the original has qty ${first}\nafter changing the copy made with structuredClone: the original has qty ${order.lines[0].qty}`;
  }));
}

async function fetches() {
  const server = http.createServer((q, s) => { if (q.url === '/') { s.setHeader('content-type', 'text/html'); s.end('<!doctype html><title>t</title>'); } else { s.statusCode = +q.url.slice(1); s.setHeader('content-type', 'application/json'); s.end('{"title":"Out of stock"}'); } }).listen(0);
  await withPage(null, async page => { await page.goto(`http://localhost:${server.address().port}/`); console.log(await page.evaluate(async () => {
    const out = []; for (const code of [200, 404, 500]) { try { const r = await fetch('/' + code); out.push(`${code}: no exception, ok = ${r.ok}, body ${JSON.stringify(await r.json())}`); } catch (e) { out.push(`${code}: ${e}`); } }
    try { await fetch('http://localhost:1/'); } catch (e) { out.push(`nobody answers: ${e.name}: ${e.message}`); } return out.join('\n'); })); });
  server.close();
}

// ---- a library of 200 functions, one of them used
async function modules() {
  const { buildSync } = require('esbuild'); const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'uth-modules-'));
  const fn = i => `function format${i}(value, options) { const parts = String(value).split(options?.separator ?? '${i}'); return parts.map(p => p.trim().padStart(${i % 9}, '0')).join('-') + '${i}'; }`;
  const names = Array.from({ length: 200 }, (_, i) => `format${i}`);
  fs.writeFileSync(path.join(dir, 'esm.js'), names.map((_, i) => 'export ' + fn(i)).join('\n'));
  fs.writeFileSync(path.join(dir, 'object.js'), names.map((_, i) => fn(i)).join('\n') + `\nexport default { ${names.join(', ')} };`);
  fs.writeFileSync(path.join(dir, 'cjs.cjs'), names.map((n, i) => `exports.${n} = ${fn(i)};`).join('\n'));
  const apps = { "import { format7 } from './esm.js'": "import { format7 } from './esm.js'; console.log(format7('a'));", "import lib from './object.js'; lib.format7": "import lib from './object.js'; console.log(lib.format7('a'));", "import { format7 } from './cjs.cjs' (CommonJS)": "import { format7 } from './cjs.cjs'; console.log(format7('a'));" };
  let n = 0; for (const [name, code] of Object.entries(apps)) { const f = path.join(dir, `app${n++}.js`); fs.writeFileSync(f, code); const r = buildSync({ entryPoints: [f], bundle: true, minify: true, write: false, format: 'esm' }); console.log(`${name.padEnd(48)} ${r.outputFiles[0].contents.length.toLocaleString('en').padStart(7)} bytes`); }
  fs.rmSync(dir, { recursive: true });
}

const jobs = { longid, numbers, equality, closures, this: lostThis, sort, dates, copy, fetch: fetches, modules };
(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } })();
