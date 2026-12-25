// See run.sh. Every measurement gets a browser context of its own, so nothing is remembered from the one before.
const { chromium } = require('playwright');
const { execSync } = require('child_process');
const certs = process.env.LAB_CERTS, median = a => [...a].sort((x, y) => x - y)[a.length >> 1], ms = x => String(Math.round(x)).padStart(5);
const key = execSync(`openssl x509 -in ${certs}/live.crt -pubkey -noout | openssl pkey -pubin -outform der | openssl dgst -sha256 -binary | base64`).toString().trim();
const versions = [['HTTP/1.1', 5443], ['HTTP/2', 5444], ['HTTP/3', 5445]];
const jobs = process.argv.slice(2).length ? process.argv.slice(2) : ['first', 'page', 'loss', 'busy'];

(async () => {
  const browser = await chromium.launch({ args: ['--no-proxy-server', '--host-resolver-rules=MAP api.lab 10.77.0.2', '--origin-to-force-quic-on=api.lab:5445', `--ignore-certificate-errors-spki-list=${key}`] });
  const open = async port => { const context = await browser.newContext(); const page = await context.newPage(); await page.goto(`https://api.lab:${port}/`); return { page, close: () => context.close() }; };
  const load = async port => {
    const { page, close } = await open(port);
    const files = await page.evaluate(async () => {
      performance.setResourceTimingBufferSize(500); const start = performance.now();
      await Promise.all(Array.from({ length: 100 }, async (_, i) => { const r = await fetch(`/${i}.bin`, { cache: 'no-store' }); await r.arrayBuffer(); }));
      return performance.getEntriesByType('resource').filter(e => e.name.endsWith('.bin')).map(e => ({ end: e.responseEnd - start, via: e.nextHopProtocol }));
    });
    await close(); return { via: files[0].via, ends: files.map(f => f.end).sort((a, b) => a - b) };
  };
  for (const [, port] of versions) { const { close } = await open(port); await close(); }

  if (jobs.includes('first')) for (const [name, port] of versions) {
    const all = [];
    for (let i = 0; i < 5; i++) { const { page, close } = await open(port); all.push(await page.evaluate(() => { const n = performance.getEntriesByType('navigation')[0]; return { via: n.nextHopProtocol, connect: n.connectEnd - n.connectStart, first: n.responseStart - n.connectStart }; })); await close(); }
    console.log(`${name.padEnd(8)} (${all[0].via}): connected after ${ms(median(all.map(a => a.connect)))} ms, first answer after ${ms(median(all.map(a => a.first)))} ms`);
  }
  if (jobs.includes('page')) for (const [name, port] of versions) {
    const all = []; for (let i = 0; i < 5; i++) all.push(await load(port));
    const at = q => ms(median(all.map(a => a.ends[Math.ceil(a.ends.length * q) - 1])));
    console.log(`${name.padEnd(8)} (${all[0].via}): 100 files after ${at(1)} ms, half after ${at(.5)}, 90 after ${at(.9)}   (${all.map(a => Math.round(a.ends[99])).join(', ')})`);
    const run = [...all].sort((x, y) => x.ends[99] - y.ends[99])[2]; console.log('   files at ' + [200, 300, 400, 500, 600, 700, 800, 1000, 1200, 1500, 1800, 2100, 2400].map(t => `${t}: ${run.ends.filter(e => e <= t).length}`).join(', '));
  }
  // Ten questions are on their way all the time, on one connection. How many answers are held up when a packet gets lost?
  // "loss": answers that fit into one packet. "busy": files of 8 KB, where the line also gets slower after every loss.
  for (const job of ['loss', 'busy']) if (jobs.includes(job)) for (const [name, port] of versions.slice(1)) {
    const { page, close } = await open(port);
    const times = await page.evaluate(async small => {
      const all = [], stop = performance.now() + 15000;
      await Promise.all(Array.from({ length: 10 }, async (_, w) => { for (let i = w; performance.now() < stop; i = (i + 10) % 100) { const t = performance.now(); const r = await fetch(small ? '/small.txt' : `/${i}.bin`, { cache: 'no-store' }); await r.arrayBuffer(); all.push(performance.now() - t); await new Promise(f => setTimeout(f, small ? Math.random() * 100 : 0)); } }));
      return all;
    }, job === 'loss');
    await close(); const o = times.sort((a, b) => a - b), at = q => ms(o[Math.ceil(o.length * q) - 1]);
    console.log(`${job}, ${name}: ${o.length} answers in 15 s; half within ${at(.5)} ms, 90 % within ${at(.9)}, 99 % within ${at(.99)}, slowest ${at(1)}; held up (more than 1.3 trips): ${(o.filter(t => t > 130).length * 100 / o.length).toFixed(1)} %`);
  }
  await browser.close();
})().catch(e => { console.error(String(e).slice(0, 500)); process.exit(1); });
