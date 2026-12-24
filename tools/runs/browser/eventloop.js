// Runs behind the lesson "The JavaScript event loop": node eventloop.js order|await|click|together|fail|starve|between|timers|clone|csv
const { withPage, median, ms } = require('./lib');
const http = require('http');

/** A page on http://localhost, so that workers and performance timers behave as on a real site. */
async function onSite(html, work) {
  const server = http.createServer((q, s) => { s.setHeader('content-type', 'text/html'); s.end(html); }).listen(0);
  try { return await withPage(null, async (page, cdp) => { await page.goto(`http://localhost:${server.address().port}/`); return work(page, cdp); }); } finally { server.close(); }
}

// ---- the order of script, microtasks and tasks
async function order() {
  await withPage('<!doctype html><title>t</title>', async page => console.log((await page.evaluate(() => new Promise(done => {
    const log = [];
    log.push('script starts');
    setTimeout(() => { log.push('timeout'); done(log); }, 0);
    fetch('data:text/plain,x').then(() => log.push('(fetch)'));
    Promise.resolve().then(() => { log.push('then 1'); }).then(() => log.push('then 2'));
    queueMicrotask(() => log.push('microtask'));
    log.push('script ends');
  }))).filter(x => x !== '(fetch)').join(' > ')));
}

// ---- await on something that is already there
async function awaits() {
  await withPage('<!doctype html><title>t</title>', async page => console.log('JavaScript: ' + (await page.evaluate(async () => {
    const log = [];
    const cache = { price: 84 };
    async function getPrice() { return cache.price; }
    async function show() { log.push('show starts'); const p = await getPrice(); log.push(`price ${p}`); }
    const shown = show();
    log.push('after the call');
    await shown;
    return log;
  })).join(' > ')));
}

// ---- a click 100 ms into 400 ms of work, with nothing to do (idle), in one piece, in pieces of 10 ms, and in a worker
async function click() {
  const page0 = `<!doctype html><title>t</title><button id="b" style="width:200px;height:100px">Click</button><script>
    const spin = ms => { const end = performance.now() + ms; while (performance.now() < end); };
    let handled = null; b.addEventListener('click', () => { handled = Date.now(); });
    async function idle() { await new Promise(r => setTimeout(r, 400)); }
    async function whole() { spin(400); }
    async function pieces() { for (let i = 0; i < 40; i++) { spin(10); await scheduler.yield(); } }
    async function timeouts() { for (let i = 0; i < 40; i++) { spin(10); await new Promise(r => setTimeout(r, 0)); } }
    async function micro() { for (let i = 0; i < 40; i++) { spin(10); await null; } }
    async function worker() { const w = new Worker(URL.createObjectURL(new Blob(['const end = performance.now() + 400; while (performance.now() < end); postMessage(1)']))); await new Promise(r => w.onmessage = r); }
  </script>`;
  for (const kind of ['idle', 'whole', 'micro', 'pieces', 'timeouts', 'worker']) {
    const waits = [], totals = [];
    for (let r = 0; r < 5; r++) await onSite(page0, async page => {
      await page.mouse.move(50, 50);
      const run = page.evaluate(async k => { handled = null; const t = performance.now(); await window[k](); return performance.now() - t; }, kind).catch(() => null);
      await new Promise(r => setTimeout(r, 100));
      const sent = Date.now();   // the page and this script read the same clock
      const up = page.mouse.down().then(() => page.mouse.up());
      totals.push(await run);
      await page.waitForFunction(() => handled !== null);
      waits.push(await page.evaluate(() => handled) - sent); await up;
    });
    console.log(`${kind.padEnd(8)} the work took ${ms(median(totals))}   the click waited ${ms(median(waits))}   (${waits.map(w => w.toFixed(0)).join(', ')})`);
  }
}

// ---- three requests of 200, 300 and 100 ms: one after the other, together, and forEach with an async function
async function together() {
  const server = http.createServer((q, s) => { const d = +new URL(q.url, 'http://x').searchParams.get('ms') || 0; setTimeout(() => { s.setHeader('content-type', q.url === '/' ? 'text/html' : 'application/json'); s.end(q.url === '/' ? '<!doctype html><title>t</title>' : String(d)); }, d); }).listen(0);
  await withPage(null, async page => {
    await page.goto(`http://localhost:${server.address().port}/`);
    const r = await page.evaluate(async () => {
      const waits = [200, 300, 100], out = {};
      const get = async ms => { const start = performance.now(); await fetch(`/x?ms=${ms}`); return [start, performance.now()]; };
      const time = async f => { const t = performance.now(); const spans = await f(); return { total: performance.now() - t, spans: spans.map(s => s.map(x => Math.round(x - t))) }; };
      await get(0);
      out['one after the other'] = await time(async () => { const l = []; for (const w of waits) l.push(await get(w)); return l; });
      out['Promise.all'] = await time(() => Promise.all(waits.map(get)));
      const late = []; const t = performance.now(); waits.forEach(async w => { late.push(await get(w)); });
      out['forEach(async)'] = { total: performance.now() - t, spans: [], finished: late.length };
      await new Promise(r => setTimeout(r, 400)); out['forEach(async)'].spans = late.map(s => s.map(x => Math.round(x - t)));
      return out;
    });
    for (const [k, v] of Object.entries(r)) console.log(`${k.padEnd(20)} goes on after ${ms(v.total)}${v.finished !== undefined ? ` with ${v.finished} of 3 answers` : ''}   ${JSON.stringify(v.spans)}`);
  });
  server.close();
}

// ---- one of three requests fails after 100 ms: when does the caller hear of it?
async function fail() {
  await withPage('<!doctype html><title>t</title>', async page => console.log(await page.evaluate(async () => {
    const after = (ms, ok) => new Promise((yes, no) => setTimeout(() => ok ? yes(ms) : no(new Error(`failed after ${ms} ms`)), ms));
    const all = () => [after(200, true), after(300, true), after(100, false)];
    const out = []; let t = performance.now();
    try { await Promise.all(all()); } catch (e) { out.push(`Promise.all: "${e.message}" caught after ${(performance.now() - t).toFixed(0)} ms`); }
    t = performance.now(); const r = await Promise.allSettled(all());
    out.push(`Promise.allSettled: after ${(performance.now() - t).toFixed(0)} ms, ${r.map(x => x.status).join(', ')}`);
    return out.join('\n');
  })));
}

// ---- the sample of the lesson: 200,000 orders as CSV, in one go and in pieces
async function csv() {
  await onSite('<!doctype html><title>t</title><button id="cancel">Cancel</button>', async page => {
    const r = await page.evaluate(async () => {
      const giveWay = globalThis.scheduler?.yield ? () => scheduler.yield() : () => new Promise(resolve => setTimeout(resolve, 0));
      const quote = value => `"${String(value).replaceAll('"', '""')}"`;
      const line = row => Object.values(row).map(quote).join(',');
      async function toCsv(rows, { signal, onProgress }) {
        const lines = []; let pause = performance.now() + 10;
        for (const [i, row] of rows.entries()) {
          lines.push(line(row));
          if (performance.now() >= pause) { onProgress(i / rows.length); await giveWay(); signal.throwIfAborted(); pause = performance.now() + 10; }
        }
        return lines.join('\r\n');
      }
      const rows = Array.from({ length: 200000 }, (_, i) => ({ id: i, customer: `Customer ${i % 977}`, city: 'Leeds', total: (i * 7919 % 100000) / 100, date: '2026-12-24', note: 'say "hi"' }));
      const tasks = []; new PerformanceObserver(l => tasks.push(...l.getEntries().map(e => e.duration))).observe({ type: 'longtask' });
      const rest = () => new Promise(r => setTimeout(r, 100));
      const out = {};
      await rest(); let t = performance.now(); const a = rows.map(line).join('\r\n'); out.whole = performance.now() - t; await rest(); out.wholeLongest = Math.max(...tasks); tasks.length = 0;
      let calls = 0; t = performance.now(); const b = await toCsv(rows, { signal: new AbortController().signal, onProgress: () => calls++ }); out.pieces = performance.now() - t; await rest(); out.piecesLongTasks = tasks.length; out.pauses = calls; out.same = a === b; out.size = a.length;
      window.start = async () => { const c = new AbortController(); cancel.onclick = () => c.abort(); const t = performance.now(); try { await toCsv(rows, { signal: c.signal, onProgress() { } }); return 'finished'; } catch (e) { return `${e.name} after ${(performance.now() - t).toFixed(0)} ms`; } };
      return out;
    });
    console.log(JSON.stringify(r));
    await page.mouse.move(20, 20); const run = page.evaluate(() => start()); await new Promise(r => setTimeout(r, 60)); await page.mouse.down(); await page.mouse.up();
    console.log('Cancel clicked after about 60 ms:', await run);
  });
}

// ---- a chain of microtasks keeps timers waiting
async function starve() {
  await withPage('<!doctype html><title>t</title>', async page => console.log(await page.evaluate(() => new Promise(done => {
    const t = performance.now(); let n = 0, busy = true;
    setTimeout(() => done(`a timeout of 0 ms ran after ${(performance.now() - t).toFixed(0)} ms and ${n.toLocaleString('en')} microtasks`), 0);
    const step = () => { n++; if (performance.now() - t < 500) Promise.resolve().then(step); };
    step();
  }))));
}

// ---- what gets its turn between 40 pieces of 10 ms: frames, and a timer that is due after 50 ms
async function between() {
  await onSite('<!doctype html><title>t</title><p>x</p>', async page => console.log(await page.evaluate(async () => {
    const spin = ms => { const end = performance.now() + ms; while (performance.now() < end); };
    const ways = { 'await null': () => null, 'scheduler.yield()': () => scheduler.yield(), 'setTimeout(0)': () => new Promise(r => setTimeout(r, 0)) };
    const out = [];
    for (const [name, way] of Object.entries(ways)) {
      let frames = 0, busy = true, timer = null; const t = performance.now();
      const frame = () => { if (busy) { frames++; requestAnimationFrame(frame); } }; requestAnimationFrame(frame);
      const timed = new Promise(r => setTimeout(() => { timer = performance.now() - t; r(); }, 50));
      for (let i = 0; i < 40; i++) { spin(10); await way(); }
      const total = performance.now() - t; busy = false; await timed;
      out.push(`${name.padEnd(18)} the work took ${total.toFixed(0)} ms, ${frames} frames in between, the 50 ms timer ran after ${timer.toFixed(0)} ms`);
      await new Promise(r => setTimeout(r, 100));
    }
    return out.join('\n');
  })));
}

// ---- how long a nested setTimeout(0) really takes, against scheduler.yield()
async function timers() {
  await onSite('<!doctype html><title>t</title>', async page => {
    const r = await page.evaluate(async () => {
      const gaps = []; let last = performance.now();
      await new Promise(done => { const next = i => setTimeout(() => { const n = performance.now(); gaps.push(n - last); last = n; i < 12 ? next(i + 1) : done(); }, 0); next(0); });
      const t1 = performance.now(); await new Promise(done => { let i = 0; const next = () => ++i < 100 ? setTimeout(next, 0) : done(); setTimeout(next, 0); }); const a = performance.now() - t1;
      const t2 = performance.now(); for (let i = 0; i < 100; i++) await scheduler.yield(); const b = performance.now() - t2;
      return { gaps: gaps.map(g => +g.toFixed(1)), a, b };
    });
    console.log(`gaps between nested timeouts: ${r.gaps.join(', ')} ms\n100 times setTimeout(0): ${ms(r.a)}   100 times scheduler.yield(): ${ms(r.b)}`);
  });
}

// ---- sending 100 MB to a worker: copied, or handed over
async function clone() {
  await onSite('<!doctype html><title>t</title>', async page => {
    const r = await page.evaluate(async () => {
      const w = new Worker(URL.createObjectURL(new Blob(['onmessage = e => postMessage(e.data.byteLength)'])));
      const send = async (transfer) => { const data = new Uint8Array(100_000_000).fill(1).buffer; const t = performance.now(); w.postMessage(data, transfer ? [data] : []); const main = performance.now() - t; const n = await new Promise(r => w.onmessage = e => r(e.data)); return { main, n, left: data.byteLength }; };
      await send(false); const out = { copy: [], move: [] };
      for (let i = 0; i < 5; i++) { out.copy.push(await send(false)); out.move.push(await send(true)); }
      return out;
    });
    for (const k of ['copy', 'move']) console.log(`${k}: the main thread was busy for ${ms(median(r[k].map(x => x.main)))}, ${r[k][0].left.toLocaleString('en')} bytes left on the sender's side`);
  });
}

const jobs = { order, await: awaits, click, together, fail, starve, between, timers, clone, csv };
(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } })();
