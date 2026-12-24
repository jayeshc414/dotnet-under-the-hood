// Runs behind the lesson "Core Web Vitals": node vitals.js visit|picture|jump|click|field
// A small shop page in good and bad versions, on a phone (390 x 780, a quarter of this processor) with 4 Mbit/s and a round
// trip of 150 ms, measured with Google's web-vitals library.
const http = require('http'), fs = require('fs'), path = require('path');
const { chromium } = require('playwright');
const { slowly } = require('./lib');
const wait = ms => new Promise(r => setTimeout(r, ms));
const library = fs.readFileSync(path.join(path.dirname(require.resolve('web-vitals')), 'web-vitals.iife.js'), 'utf8');

// ---------------------------------------------------------------- the shop
const files = { '/site.css': { type: 'text/css', body: 'body{font:18px/1.5 system-ui;margin:0 16px}img{display:block;max-width:100%;height:auto}.hero{width:100%}.thumbs{display:flex;flex-wrap:wrap;gap:12px;margin-top:24px}.thumbs img{width:240px;height:135px}button{font:inherit;padding:12px 20px}.ad{background:#f3d9b1;height:90px}' } };
/** Draws something as busy as a photo and keeps it in memory, so that no pictures have to be in the repository. */
async function draw(browser) {
  const page = await browser.newPage();
  for (const [name, w, h, type, quality] of [['/hero.jpg', 2400, 1350, 'image/jpeg', .92], ['/hero.webp', 1200, 675, 'image/webp', .75], ['/thumb.jpg', 480, 270, 'image/jpeg', .92]]) {
    files[name] = { type, body: Buffer.from(await page.evaluate(async ([w, h, type, quality]) => {
      const c = new OffscreenCanvas(w, h), g = c.getContext('2d'), s = w / 1200; let seed = 7; const r = () => (seed = seed * 16807 % 2147483647) / 2147483647;
      g.fillStyle = '#9fb8ac'; g.fillRect(0, 0, w, h);
      for (let i = 0; i < 1500; i++) { g.fillStyle = `hsla(${120 + r() * 80},${20 + r() * 40}%,${25 + r() * 50}%,${.15 + r() * .5})`; g.beginPath(); g.ellipse(r() * w, r() * h, (4 + r() * 60) * s, (2 + r() * 24) * s, r() * 3, 0, 7); g.fill(); }
      const d = g.getImageData(0, 0, w, h); for (let i = 0; i < d.data.length; i += 4) { const n = (r() - .5) * 8; for (const k of [0, 1, 2]) d.data[i + k] += n; } g.putImageData(d, 0, 0);
      const u = new Uint8Array(await (await c.convertToBlob({ type, quality })).arrayBuffer()); let t = ''; for (let i = 0; i < u.length; i += 8192) t += String.fromCharCode(...u.subarray(i, i + 8192)); return btoa(t);
    }, [w, h, type, quality]), 'base64') };
  }
  await page.close();
}
const head = '<!doctype html><html lang=en><meta charset=utf-8><title>Kettle</title><link rel=icon href=data:,><link rel=stylesheet href=/site.css>';
const thumbs = more => `<div class=thumbs>${Array.from({ length: 12 }, (_, i) => `<img alt="" width=240 height=135 ${more} src=/thumb.jpg?${i}>`).join('')}</div>`;
const product = (hero, others = '') => `<h1>Kettle</h1>${hero}<p id=text>Boils a litre in two minutes and switches itself off. The handle stays cool.</p><button id=buy>Add to basket</button><p id=more>Two years of guarantee. Free returns within thirty days, and spare parts for ten years.</p>${others}`;
const size = 'width=860 height=484', ad = 'setTimeout(()=>{document.getElementById("top").innerHTML="<div class=ad id=ad>Free delivery this week</div>"},1100)';
const orders = 'const names=["Ada","Grace","Linus","Barbara","Alan"],orders=Array.from({length:4000},(_,i)=>({id:i,name:names[i%5]+" "+i,total:i*7%500}));const row=o=>`<tr><td>${o.id}</td><td>${o.name}</td><td>${o.total}</td></tr>`;const hits=t=>orders.filter(o=>o.name.toLowerCase().includes(t.toLowerCase()));';
const table = '<label for=q>Search</label> <input id=q><table><tbody id=rows></tbody></table>';
const pages = {
  // everything wrong at once: drawn in the browser, a picture without a size, a late banner, and a click that has to wait
  visit: `${head}<div id=top></div><div id=app></div><script src=/all.js></script>`,
  // drawn in the browser, in the HTML, "lazy", first in line, first and small
  client: `${head}<div id=app></div><script src=/app.js></script>`,
  html: head + product(`<img class=hero alt=Kettle ${size} src=/hero.jpg>`, thumbs('')),
  lazy: head + product(`<img class=hero alt=Kettle ${size} loading=lazy src=/hero.jpg>`, thumbs('')),
  first: head + product(`<img class=hero alt=Kettle ${size} fetchpriority=high src=/hero.jpg>`, thumbs('loading=lazy')),
  small: head + product(`<img class=hero alt=Kettle ${size} fetchpriority=high src=/hero.webp>`, thumbs('loading=lazy')),
  jumps: `${head}<div id=top></div>${product('<img class=hero alt=Kettle src=/hero.jpg>')}<script>${ad}</script>`,
  stays: `${head}<div id=top style="min-height:90px"></div>${product(`<img class=hero alt=Kettle ${size} src=/hero.jpg>`)}<script>${ad}</script>`,
  // everything in the handler; the letter first and the list in slices; a quick handler behind somebody else's work
  busy: `${head}${table}<script>${orders}q.oninput=()=>{const t=performance.now();rows.innerHTML=hits(q.value).map(row).join("");(window.own??=[]).push([t,performance.now()])}</script>`,
  slices: `${head}${table}<script>${orders}let last;q.oninput=async()=>{const mine=last={};await new Promise(r=>requestAnimationFrame(()=>setTimeout(r)));const all=hits(q.value);rows.textContent="";for(let i=0;i<all.length;i+=100){if(mine!==last)return;rows.insertAdjacentHTML("beforeend",all.slice(i,i+100).map(row).join(""));await scheduler.yield()}(window.done??=[]).push(performance.now())}</script>`,
  other: `${head}<button id=q>Menu</button><p id=rows></p><script>q.onclick=()=>{rows.textContent="open"};setInterval(()=>{const end=performance.now()+300;while(performance.now()<end);},350)</script>`
};
files['/app.js'] = { type: 'text/javascript', body: `/* ${'the framework and the rest of the app '.repeat(4800)} */\nfetch('/api/product').then(r=>r.json()).then(p=>{document.getElementById('app').innerHTML=${JSON.stringify(product(`<img class=hero alt=Kettle ${size} src=/hero.jpg>`, thumbs('')))}})` };
files['/all.js'] = { type: 'text/javascript', body: files['/app.js'].body.replace(` ${size}`, '').replace(JSON.stringify(size), '""').replace('width=860 height=484 ', '').replace(/\}\)$/, `;${ad.replace('1100', '2200')};document.getElementById('buy').onclick=e=>{const end=performance.now()+320;while(performance.now()<end);e.target.textContent='In the basket'}})`) };
const server = http.createServer(async (q, r) => {
  const p = q.url.split('?')[0]; if (p === '/api/product') { await wait(100); return r.setHeader('content-type', 'application/json').end('{"name":"Kettle"}'); }
  if (files[p]) return r.setHeader('content-type', files[p].type).end(files[p].body);
  const html = pages[p.slice(1)]; if (html) { if (p !== '/client') await wait(100); return r.setHeader('content-type', 'text/html').end(html); } r.writeHead(404).end();
});

// ---------------------------------------------------------------- measuring
const setup = `${library};window.v={};for(const[n,f]of[['FCP','onFCP'],['LCP','onLCP'],['CLS','onCLS'],['INP','onINP'],['TTFB','onTTFB']])webVitals[f](m=>{v[n]=m.value},{reportAllChanges:true,durationThreshold:16});window.shifts=[];new PerformanceObserver(l=>{for(const e of l.getEntries())shifts.push({at:Math.round(e.startTime),value:+e.value.toFixed(3),what:e.sources.map(s=>s.node?.id||s.node?.tagName)})}).observe({type:'layout-shift',buffered:true});window.events=[];new PerformanceObserver(l=>{for(const e of l.getEntries())if(e.interactionId)events.push({name:e.name,at:Math.round(e.startTime),delay:Math.round(e.processingStart-e.startTime),work:Math.round(e.processingEnd-e.processingStart),show:Math.round(e.startTime+e.duration-e.processingEnd),all:e.duration})}).observe({type:'event',buffered:true,durationThreshold:16})`;
async function open(browser, name, { rtt = 150, mbit = 4, slow = 4 } = {}) {
  const line = await slowly(server.address().port, { rtt, mbit }), context = await browser.newContext({ viewport: { width: 390, height: 780 } }), page = await context.newPage(), cdp = await context.newCDPSession(page);
  if (slow > 1) await cdp.send('Emulation.setCPUThrottlingRate', { rate: slow });
  await page.addInitScript(setup); await page.goto(`http://localhost:${line.port}/${name}`, { waitUntil: 'load', timeout: 60000 }); await wait(400);
  return { page, close: async () => { await context.close(); line.close(); } };
}
const ms = v => `${Math.round(v)} ms`;
async function visit(browser) {
  const { page, close } = await open(browser, 'visit'); await wait(2400); await page.click('#buy'); await wait(1600);
  const r = await page.evaluate(() => ({ v, shifts, clicked: events.find(e => e.name === 'pointerdown')?.at ?? events[0]?.at, buy: document.getElementById('buy').textContent, size: document.querySelector('.hero').getAttribute('width') })); console.log(`first text ${ms(r.v.FCP)}, largest ${ms(r.v.LCP)}, CLS ${r.v.CLS.toFixed(3)} (${r.shifts.map(s => `${s.at} ms ${s.value}`).join(', ')}), INP ${ms(r.v.INP)} (click at ${r.clicked} ms); picture ${r.size ? 'with' : 'without'} a size, button "${r.buy}"`); await close();
}
async function picture(browser) {
  console.log(Object.entries(files).map(([n, f]) => `${n} ${Math.round(f.body.length / 1024)} KB`).join(', '));
  for (const name of ['client', 'html', 'lazy', 'first', 'small']) {
    const { page, close } = await open(browser, name); await page.waitForFunction(() => document.querySelector('.hero')?.complete); await wait(500);
    const r = await page.evaluate(() => ({ v, t: [...performance.getEntriesByType('navigation'), ...performance.getEntriesByType('resource')].filter(e => !/thumb/.test(e.name)).map(e => `${e.name.split('/').pop()} ${Math.round(e.startTime)}–${Math.round(e.responseEnd)}`) }));
    console.log(`${name.padEnd(7)} first text ${ms(r.v.FCP)}, largest ${ms(r.v.LCP)}   ${r.t.join(', ')}`); await close();
  }
}
async function jump(browser) {
  for (const name of ['jumps', 'stays']) {
    const { page, close } = await open(browser, name), before = await page.evaluate(() => Math.round(document.getElementById('buy').getBoundingClientRect().top)), at = () => page.evaluate(() => Math.round(document.getElementById('buy').getBoundingClientRect().top));
    await wait(1500); const r = await page.evaluate(() => ({ v, shifts })); console.log(`${name}: CLS ${r.v.CLS?.toFixed(3)}, the button ends at ${await at()} px (${before} px when the page had loaded); ${r.shifts.map(s => `${s.at} ms ${s.value} (${s.what})`).join(', ') || 'nothing moved'}`); await close();
  }
}
async function click(browser) {
  for (const name of ['busy', 'slices', 'other']) {
    const { page, close } = await open(browser, name, { rtt: 1, mbit: 100 }); if (name === 'other') await wait(600);
    if (name === 'other') for (let i = 0; i < 4; i++) { await page.mouse.click(60, 30); await wait(430); } else { await page.click('#q'); await page.keyboard.type('a', { delay: 0 }); await wait(1500); await page.keyboard.type('d'); await wait(1500); }
    const r = await page.evaluate(() => ({ v, worst: events.sort((a, b) => b.all - a.all)[0], done: window.done?.map(d => Math.round(d - Math.max(...events.filter(e => e.at < d && e.name === 'keydown').map(e => e.at)))), own: window.own?.sort((a, b) => b[1] - b[0] - a[1] + a[0])[0] })), work = r.own ? Math.round(r.own[1] - r.own[0]) : r.worst.work;
    console.log(`${name}: INP ${ms(r.v.INP)} = waiting ${r.worst.delay} + work ${work} + drawing ${r.worst.all - r.worst.delay - work} (${r.worst.name})${r.done ? `, the whole list after ${r.done.join(' and ')} ms` : ''}`); await close();
  }
}
/** The same page for 20 visitors with different phones and lines. */
const visitors = [[20, 100, 1], [20, 100, 1], [30, 50, 1], [30, 50, 2], [40, 50, 1], [40, 30, 2], [50, 30, 2], [50, 20, 4], [60, 20, 2], [60, 20, 4], [80, 15, 4], [80, 10, 2], [100, 10, 4], [100, 10, 4], [120, 8, 4], [120, 6, 4], [150, 5, 4], [150, 4, 6], [200, 3, 6], [300, 1.6, 6]];
async function field(browser) {
  for (const name of ['client', 'small']) {
    const all = []; for (let i = 0; i < 20; i += 5) all.push(...await Promise.all(visitors.slice(i, i + 5).map(async ([rtt, mbit, slow]) => { const { page, close } = await open(browser, name, { rtt, mbit, slow }); await page.waitForFunction(() => document.querySelector('.hero')?.complete); await wait(300); const x = await page.evaluate(() => v.LCP); await close(); return Math.round(x); })));
    const sorted = [...all].sort((a, b) => a - b); console.log(`${name}: ${sorted.join(' ')}   the middle ${sorted[9]}, 75th percentile ${sorted[14]}, average ${Math.round(all.reduce((a, b) => a + b) / 20)}, my own machine ${all[0]}`);
  }
}

const jobs = { visit, picture, jump, click, field }, wanted = process.argv.slice(2);
(async () => { await new Promise(r => server.listen(0, r)); const browser = await chromium.launch(); try { await draw(browser); for (const j of wanted.length ? wanted : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](browser); } } finally { await browser.close(); server.close(); server.closeAllConnections(); } })().catch(e => { console.error(e); process.exitCode = 1; });
