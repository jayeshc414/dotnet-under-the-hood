// Runs behind the Blazor parts of the frontend lessons: node run.js wait|rows|keys|search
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

/** Runs `act` and returns which components rendered and how many texts and elements changed on the page. */
const watch = async (page, act) => {
  await page.evaluate(async () => { await DotNet.invokeMethodAsync('blazor', 'TakeCounts'); window.changes = []; window.seen = new MutationObserver(l => changes.push(...l)); seen.observe(document.getElementById('app'), { subtree: true, childList: true, characterData: true }); });
  await act(); await page.waitForTimeout(100);
  return page.evaluate(async () => { seen.disconnect(); return { runs: await DotNet.invokeMethodAsync('blazor', 'TakeCounts'), changes: changes.length }; });
};

// ---- one letter above 200 rows
async function rows() {
  await withPage(null, async page => {
    await page.goto(url + '?rows'); await page.waitForSelector('#note');
    for (const kind of ['the order as an object', 'its values one by one']) {
      if (kind.startsWith('its')) { await page.click('#flat'); await page.waitForTimeout(100); }
      await page.focus('#note'); const r = await watch(page, () => page.keyboard.type('a'));
      console.log(`${kind}: ${JSON.stringify(r.runs)}, ${r.changes} change(s) on the page`);
    }
  });
}

// ---- a list without and with @key
async function keys() {
  await withPage(null, async page => {
    await page.goto(url + '?keys'); await page.waitForSelector('#keyed');
    for (const list of ['#plain', '#keyed']) { const inputs = page.locator(`${list} input`); await inputs.nth(0).fill('2'); await inputs.nth(2).fill('5'); }
    const state = list => page.evaluate(l => [...document.querySelectorAll(`${l} li`)].map(li => `${li.textContent.trim()} ${li.querySelector('input').value}`).join(', '), list);
    console.log('before:   ', await state('#plain')); await page.click('#remove'); await page.waitForTimeout(100);
    console.log('no key:   ', await state('#plain')); console.log('with @key:', await state('#keyed'));
  });
}

// ---- two letters, 100 ms apart, and the slow answer comes last
async function search() {
  await withPage(null, async page => {
    await page.goto(url + '?search'); await page.waitForSelector('#safe');
    for (const id of ['plain', 'safe']) { await page.focus('#' + id); await page.keyboard.type('k'); await page.waitForTimeout(100); await page.keyboard.type('e'); await page.waitForTimeout(700); console.log(`${id}: the field says "${await page.inputValue('#' + id)}", the list says "${await page.textContent(`#${id}-list`)}"`); }
  });
}

const jobs = { wait, rows, keys, search };
withApp(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } }).catch(e => { console.error(e); process.exitCode = 1; });
