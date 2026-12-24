// Shared by the browser runs: start Chromium, open a page from a string, record what the main thread did.
const { chromium } = require('playwright');

/** Runs `work(page, cdp)` on a fresh page showing `html`, at 1x CPU unless `slow` says otherwise. */
async function withPage(html, work, { width = 1280, height = 800, slow = 1, setup } = {}) {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width, height } });
    const page = await context.newPage();
    if (setup) await setup(page, context);
    const cdp = await context.newCDPSession(page);
    if (slow > 1) await cdp.send('Emulation.setCPUThrottlingRate', { rate: slow });
    if (html) await page.setContent(html, { waitUntil: 'load' });
    return await work(page, cdp, browser);
  } finally { await browser.close(); }
}

/** Records Chromium's timeline while `work` runs and returns its complete events, in milliseconds from the first one. */
async function trace(cdp, work, categories = ['devtools.timeline', 'disabled-by-default-devtools.timeline', 'blink.user_timing', 'cc', 'loading']) {
  const events = [];
  cdp.on('Tracing.dataCollected', e => events.push(...e.value));
  const done = new Promise(r => cdp.once('Tracing.tracingComplete', r));
  await cdp.send('Tracing.start', { transferMode: 'ReportEvents', traceConfig: { includedCategories: categories } });
  const result = await work();
  await cdp.send('Tracing.end');
  await done;
  const spans = events.filter(e => e.ph === 'X' || e.ph === 'I' || e.ph === 'R').sort((a, b) => a.ts - b.ts);
  const t0 = spans.length ? spans[0].ts : 0;
  return { result, events, spans: spans.map(e => ({ name: e.name, at: (e.ts - t0) / 1000, ms: (e.dur || 0) / 1000, args: e.args, tid: e.tid, pid: e.pid, ts: e.ts })) };
}

/**
 * A slow line in front of localhost:`port`: opening a connection costs one round trip, everything is late by half a round trip,
 * and all connections share `mbit` megabits a second downwards. Returns the new port, the bytes that went through, and close().
 */
async function slowly(port, { rtt = 100, mbit = 10 } = {}) {
  const net = require('net'), sockets = new Set(), bytes = { down: 0, up: 0 }; let free = 0, open = true;
  const server = net.createServer(client => {
    if (!open) return client.destroy();
    const ready = performance.now() + rtt, target = net.connect(port, 'localhost');
    const pipe = (from, to, down) => {
      // Timers are rounded to milliseconds and could overtake each other, so each one takes whatever is first in the queue.
      let last = ready; const queue = [];
      const later = act => { queue.push(act); setTimeout(() => queue.shift()(), Math.max(0, last - performance.now())); };
      from.on('data', chunk => {
        bytes[down ? 'down' : 'up'] += chunk.length;
        const now = performance.now(); if (down) free = Math.max(free, now) + chunk.length * 8 / (mbit * 1000);
        last = Math.max(last, (down ? free : now) + rtt / 2); later(() => { if (to.writable) to.write(chunk); });
      });
      from.on('end', () => later(() => to.end()));
    };
    pipe(client, target, false); pipe(target, client, true);
    for (const s of [client, target]) { sockets.add(s); s.on('error', () => { }); s.on('close', () => sockets.delete(s)); }
    client.on('close', () => target.destroy());
    // The server may hang up while its last bytes are still on the way: they arrive, and then the line ends.
    target.on('close', failed => { if (failed) client.destroy(); });
  });
  await new Promise(r => server.listen(0, r));
  return { port: server.address().port, bytes, cut: () => { open = false; sockets.forEach(s => s.destroy()); }, mend: () => { open = true; }, close: () => { sockets.forEach(s => s.destroy()); server.close(); } };
}

const sum = (list, f) => list.reduce((a, x) => a + f(x), 0);
/** Total time and number of the named events. */
const total = (spans, ...names) => { const hit = spans.filter(s => names.includes(s.name)); return { count: hit.length, ms: sum(hit, s => s.ms) }; };
const median = list => { const s = [...list].sort((a, b) => a - b); return s[Math.floor(s.length / 2)]; };
const ms = v => v.toFixed(1).padStart(7) + ' ms';

module.exports = { withPage, trace, slowly, total, median, ms, sum };
