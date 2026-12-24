// Runs behind the Blazor parts of the frontend lessons: node run.js wait
// Starts the app in this folder, drives it with a headless Chromium and stops it again.
const { spawn } = require('child_process');
const { withPage, median, ms } = require('../browser/lib');
const url = 'http://localhost:8095/';

async function withApp(work) {
  const app = spawn('dotnet', ['run', '-c', 'Release', '--no-launch-profile', '--urls', url], { cwd: __dirname, detached: true, stdio: ['ignore', 'pipe', 'inherit'] });
  try {
    await new Promise((resolve, reject) => {
      app.stdout.on('data', d => { if (String(d).includes('Now listening')) resolve(); });
      app.on('exit', code => reject(new Error(`the app stopped with code ${code}`)));
    });
    return await work();
  } finally { app.removeAllListeners('exit'); process.kill(-app.pid); }
}

// ---- a click 100 ms into 400 ms of C# work
async function wait() {
  for (const kind of ['idle', 'whole', 'run', 'completed', 'yield', 'delay']) {
    const waits = [], totals = [];
    await withPage(null, async page => {
      await page.goto(url); await page.waitForSelector('#b'); await page.mouse.move(50, 50); await page.mouse.click(50, 50); await page.waitForTimeout(200);
      for (let r = 0; r < 5; r++) {
        const run = page.evaluate(k => DotNet.invokeMethodAsync('blazor', 'Work', k), kind);
        await new Promise(r => setTimeout(r, 100));
        const sent = Date.now();
        const up = page.mouse.down().then(() => page.mouse.up());
        totals.push(await run); await up;
        await page.waitForFunction(() => DotNet.invokeMethodAsync('blazor', 'Handled').then(h => h > 0));
        waits.push(await page.evaluate(() => DotNet.invokeMethodAsync('blazor', 'Handled')) - sent);
      }
    });
    console.log(`${kind.padEnd(10)} the work took ${ms(median(totals))}   the click waited ${ms(median(waits))}   (${waits.join(', ')})`);
  }
}

const jobs = { wait };
withApp(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } }).catch(e => { console.error(e); process.exitCode = 1; });
