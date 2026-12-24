// node rendering.js [thrash|pipeline|animate|scripts] : what the browser does between HTML and pixels, measured in Chromium.
const { withPage, trace, total, median, ms } = require('./lib');
const http = require('http');

const cards = n => `<!doctype html><style>
  body { font: 16px sans-serif; margin: 0 } .grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px }
  .card { border: 1px solid #ccc; padding: 8px }</style><div class="grid">` +
  Array.from({ length: n }, (_, i) => `<div class="card"><h3>Order ${i}</h3><p>${'Kettle, blue. '.repeat(1 + i % 5)}</p></div>`).join('') + '</div>';

// ---- 1,000 cards get the height of their text as a fixed height: read and write in turns, or all reads first
async function thrash() {
  for (const n of [250, 500, 1000]) {
    const runs = { turns: [], batched: [] }; const layouts = {};
    for (let r = 0; r < 5; r++) for (const mode of ['turns', 'batched']) {
      await withPage(cards(n), async (page, cdp) => {
        const t = await trace(cdp, () => page.evaluate(mode => {
          const cards = [...document.querySelectorAll('.card')];
          const start = performance.now();
          if (mode === 'turns') for (const c of cards) c.style.height = c.offsetHeight + 10 + 'px';
          else { const h = cards.map(c => c.offsetHeight); cards.forEach((c, i) => c.style.height = h[i] + 10 + 'px'); }
          document.body.offsetHeight; // the last layout belongs to the work as well
          return performance.now() - start;
        }, mode));
        runs[mode].push(t.result); layouts[mode] = total(t.spans, 'Layout').count;
      });
    }
    for (const mode of ['turns', 'batched'])
      console.log(`${String(n).padStart(5)} cards, ${mode.padEnd(8)} ${ms(median(runs[mode]))}  layouts ${layouts[mode]}`);
  }
}

// ---- the first load of a page: how long each stage took
async function pipeline() {
  const html = cards(1000);
  const server = http.createServer((q, s) => { s.setHeader('content-type', 'text/html'); s.end(html); }).listen(0);
  const url = `http://localhost:${server.address().port}/`;
  const all = [];
  for (let r = 0; r < 5; r++) await withPage(null, async (page, cdp) => {
    const t = await trace(cdp, async () => { await page.goto(url, { waitUntil: 'load' }); await page.waitForTimeout(300); });
    const s = t.spans;
    all.push({ parse: total(s, 'ParseHTML').ms, style: total(s, 'UpdateLayoutTree').ms, layout: total(s, 'Layout').ms, prepaint: total(s, 'PrePaint').ms, paint: total(s, 'Paint').ms, layerize: total(s, 'Layerize').ms, commit: total(s, 'Commit').ms });
  });
  server.close();
  console.log('1,000 cards, first load, median of 5:');
  for (const k of Object.keys(all[0])) console.log('  ' + k.padEnd(9) + ms(median(all.map(a => a[k]))));
  const n = await withPage(html, page => page.evaluate(() => document.querySelectorAll('*').length));
  console.log(`  elements ${n}, HTML ${(html.length / 1024).toFixed(0)} KB`);
}

// ---- move a box for one second by left, by transform, or change its colour: which stages run, and what happens while the main thread is blocked
async function animate() {
  const page = `<!doctype html><style>body{margin:0} #box{position:absolute;top:40px;left:0;width:120px;height:120px;background:teal;color:white}
    .left{animation:l 1s linear forwards} .transform{animation:t 1s linear forwards} .colour{animation:c 1s linear forwards}
    @keyframes l{to{left:600px}} @keyframes t{to{transform:translateX(600px)}} @keyframes c{to{background-color:purple}}</style>` +
    Array.from({ length: 600 }, (_, i) => `<p>line ${i}</p>`).join('') + '<div id="box">box</div>';
  for (const kind of ['left', 'transform', 'colour']) {
    const t = await withPage(page, (p, cdp) => trace(cdp, async () => {
      await p.evaluate(k => { document.getElementById('box').className = k; }, kind); await p.waitForTimeout(1200);
    }));
    const s = t.spans;
    console.log(`${kind.padEnd(9)} style ${String(total(s, 'UpdateLayoutTree').count).padStart(3)}  layout ${String(total(s, 'Layout').count).padStart(3)}  paint ${String(total(s, 'Paint').count).padStart(3)}  main thread ${ms(total(s, 'UpdateLayoutTree', 'Layout', 'PrePaint', 'Paint', 'Layerize', 'Commit').ms)}`);
  }
}

// ---- where a script tag stops the parser: plain, async, defer, module. The script takes 400 ms to arrive.
async function scripts() {
  const server = http.createServer((q, s) => {
    if (q.url.startsWith('/app.js')) { setTimeout(() => { s.setHeader('content-type', 'text/javascript'); s.end('window.ran = performance.now(); window.rows = document.querySelectorAll("p").length;'); }, 400); return; }
    const attr = decodeURIComponent(q.url.slice(2));
    s.setHeader('content-type', 'text/html');
    s.end(`<!doctype html><title>t</title><script ${attr} src="/app.js?${Math.random()}"></script><h1>Orders</h1>` + '<p>row</p>'.repeat(500));
  }).listen(0);
  for (const attr of ['', 'async', 'defer', 'type="module"']) {
    const out = [];
    for (let r = 0; r < 5; r++) await withPage(null, async page => {
      await page.goto(`http://localhost:${server.address().port}/?${encodeURIComponent(attr)}`, { waitUntil: 'load' });
      await page.waitForTimeout(100);
      out.push(await page.evaluate(() => ({ fcp: performance.getEntriesByName('first-contentful-paint')[0]?.startTime, dcl: performance.getEntriesByType('navigation')[0].domContentLoadedEventStart, ran: window.ran, rows: window.rows })));
    });
    const m = k => median(out.map(o => o[k]));
    console.log(`<script ${attr}>`.padEnd(26) + `first text ${ms(m('fcp'))}   script ran ${ms(m('ran'))} with ${m('rows')} rows in the DOM   DOMContentLoaded ${ms(m('dcl'))}`);
  }
  server.close();
}

// ---- the main thread is busy for 500 ms in the middle of the animation: how many frames still reach the screen
async function blocked() {
  const page = `<!doctype html><style>body{margin:0} #box{position:absolute;top:40px;left:0;width:120px;height:120px;background:teal}
    .left{animation:l 1s linear forwards} .transform{animation:t 1s linear forwards}
    @keyframes l{to{left:600px}} @keyframes t{to{transform:translateX(600px)}}</style><div id="box"></div>`;
  for (const kind of ['left', 'transform']) {
    const counts = [];
    for (let r = 0; r < 5; r++) counts.push(await withPage(page, async (p, cdp) => {
      const t = await trace(cdp, async () => {
        await p.evaluate(k => { document.getElementById('box').className = k;
          setTimeout(() => { performance.mark('busy'); const end = performance.now() + 500; while (performance.now() < end); performance.mark('free'); }, 250); }, kind);
        await p.waitForTimeout(1200);
      }, ['devtools.timeline', 'disabled-by-default-devtools.timeline', 'devtools.timeline.frame', 'disabled-by-default-devtools.timeline.frame', 'blink.user_timing']);
      const at = n => t.events.find(e => e.name === n).ts;
      const [from, to] = [at('busy'), at('free')];
      return t.events.filter(e => e.name === 'DrawFrame' && e.ts > from && e.ts < to).length;
    }));
    console.log(`${kind.padEnd(9)} frames drawn in the 500 ms the main thread was busy: ${median(counts)} (${counts.join(', ')})`);
  }
}

// ---- the first milliseconds of the two loops from \`thrash\`, for drawing them
async function timeline() {
  for (const mode of ['turns', 'batched']) {
    const t = await withPage(cards(1000), (page, cdp) => trace(cdp, () => page.evaluate(mode => {
      const cards = [...document.querySelectorAll('.card')];
      performance.mark('go');
      if (mode === 'turns') for (const c of cards) c.style.height = c.offsetHeight + 10 + 'px';
      else { const h = cards.map(c => c.offsetHeight); cards.forEach((c, i) => c.style.height = h[i] + 10 + 'px'); }
      document.body.offsetHeight; performance.mark('end');
    }, mode)));
    const go = t.events.find(e => e.name === 'go').ts;
    const own = t.spans.filter(s => s.ts >= go && ['Layout', 'UpdateLayoutTree'].includes(s.name)).slice(0, mode === 'turns' ? 24 : 4);
    console.log(mode, 'ends at', ((t.events.find(e => e.name === 'end').ts - go) / 1000).toFixed(1), own.map(s => `${s.name === 'Layout' ? 'L' : 'S'}@${((s.ts - go) / 1000).toFixed(2)}+${s.ms.toFixed(2)}`).join(' '));
  }
}

// ---- a stylesheet that takes 400 ms to arrive, and a small inline script after it
async function styles() {
  const server = http.createServer((q, s) => {
    if (q.url.startsWith('/site.css')) { setTimeout(() => { s.setHeader('content-type', 'text/css'); s.end('h1 { color: teal }'); }, 400); return; }
    s.setHeader('content-type', 'text/html');
    const media = q.url.includes('print') ? 'media="print"' : '';
    s.end(`<!doctype html><title>t</title><link rel="stylesheet" ${media} href="/site.css?${Math.random()}"><h1>Orders</h1><script>window.ran = performance.now()</script>` + '<p>row</p>'.repeat(500));
  }).listen(0);
  for (const kind of ['screen', 'print']) {
    const out = [];
    for (let r = 0; r < 5; r++) await withPage(null, async page => {
      await page.goto(`http://localhost:${server.address().port}/${kind}`, { waitUntil: 'load' }); await page.waitForTimeout(100);
      out.push(await page.evaluate(() => ({ fcp: performance.getEntriesByName('first-contentful-paint')[0]?.startTime, ran: window.ran })));
    });
    console.log(`stylesheet for ${kind.padEnd(7)} first text ${ms(median(out.map(o => o.fcp)))}   inline script after it ran at ${ms(median(out.map(o => o.ran)))}`);
  }
  server.close();
}

// ---- the same long list, with and without content-visibility: auto on the cards
async function skip() {
  for (const n of [1000, 5000]) for (const css of ['', '.card { content-visibility: auto; contain-intrinsic-size: auto 120px }']) {
    const runs = [];
    const html = cards(n).replace('</style>', css + '</style>');
    const server = http.createServer((q, s) => { s.setHeader('content-type', 'text/html'); s.end(html); }).listen(0);
    for (let r = 0; r < 5; r++) await withPage(null, async (page, cdp) => {
      const t = await trace(cdp, async () => { await page.goto(`http://localhost:${server.address().port}/`, { waitUntil: 'load' }); await page.waitForTimeout(300); });
      runs.push(total(t.spans, 'Layout').ms);
    });
    server.close();
    console.log(`${n} cards ${css ? 'content-visibility: auto' : 'as usual               '}  layout ${ms(median(runs))}`);
  }
}

const jobs = { thrash, pipeline, animate, blocked, scripts, styles, skip, timeline };
(async () => { for (const name of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log('== ' + name); await jobs[name](); } })();
