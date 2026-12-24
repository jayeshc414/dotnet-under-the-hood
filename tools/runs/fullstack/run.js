// Runs behind the lessons on full-stack web apps: node run.js guard|errors|complain|twice|jump, and node signin.js
// Starts the API in this folder, drives its pages with a headless Chromium and stops it again.
const { spawn } = require('child_process');
const path = require('path');
const { withPage } = require('../browser/lib');
const { bundle } = require('../react/run');
const url = 'http://localhost:8096', wait = ms => new Promise(r => setTimeout(r, ms));

async function withServer(work, ...options) {
  const app = spawn('dotnet', ['run', '-c', 'Release', '--no-launch-profile', '--urls', url, ...options], { cwd: __dirname, detached: true, stdio: ['ignore', 'pipe', 'inherit'] });
  try {
    await new Promise((resolve, reject) => { app.stdout.on('data', d => { if (String(d).includes('Now listening')) resolve(); }); app.on('exit', code => reject(new Error(`the app stopped with code ${code}`))); });
    return await work();
  } finally { app.removeAllListeners('exit'); process.kill(-app.pid); }
}
const bundles = {};
/** Opens the page `name` of src/<file>.tsx and hands it to `act`. */
const open = async (file, name, act) => withPage(null, async page => {
  page.on('pageerror', e => console.error(name, e.message));
  const js = bundles[file] ??= await bundle(path.join(__dirname, 'src', `${file}.tsx`));
  await page.goto(url); await page.addScriptTag({ content: js }); await page.evaluate(n => show(n), name); await page.waitForTimeout(30);
  return act(page);
});

// ---- a script that doesn't use the page
async function guard() {
  for (const path of ['/api/unchecked', '/api/orders']) {
    const r = await fetch(url + path, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ email: 'x@example.com', quantity: -3, address: { street: 'Main Street 1', postCode: '12345' } }) });
    console.log(`${path}: ${r.status} ${await r.text()}`);
  }
}

// ---- the API finds four mistakes: how many reach a field?
async function errors() {
  for (const name of ['asTheyCome', 'mapped']) await open('forms', name, async page => {
    const [response] = await Promise.all([page.waitForResponse('**/api/orders'), page.click('button')]); await page.waitForTimeout(50);
    console.log(`${name}: ${response.status()} with ${Object.keys((await response.json()).errors).join(', ')}\n   on the page: ${JSON.stringify(await page.locator('.error').allTextContents())}, focus on ${await page.evaluate(() => document.activeElement.id || document.activeElement.tagName)}`);
  });
}

// ---- an address, letter by letter: when is an error on the screen?
async function complain() {
  const text = 'ada@example.com';
  for (const name of ['onChange', 'onBlur', 'onTouched', 'onSubmit']) await open('forms', name, async page => {
    const states = []; const look = async what => { await page.waitForTimeout(20); states.push(`${what}${await page.locator('.error').count() ? '✗' : '·'}`); };
    await page.focus('#email'); for (const c of text) { await page.keyboard.type(c); await look(c); }
    await page.fill('#email', ''); await page.keyboard.type('ada@example'); await page.focus('#next'); await look(' left with "ada@example" ');
    await page.focus('#email'); await page.keyboard.press('End'); for (const c of '.com') { await page.keyboard.type(c); await look(c); }
    console.log(`${name.padEnd(9)} ${states.join(' ')}`);
  });
}

// ---- a double click, and an answer that takes too long
async function twice() {
  for (const [name, clicks] of [['payPlain', 2], ['payGuard', 2], ['payRetry', 1], ['payKey', 1]]) await open('forms', name, async page => {
    await fetch(url + '/api/pay/orders', { method: 'DELETE' }); const t0 = Date.now(), requests = [];
    page.on('request', r => { if (r.url().endsWith('/api/pay')) requests.push(Date.now() - t0); });
    for (let i = 0; i < clicks; i++) { await page.mouse.click(20, 18); if (i < clicks - 1) await wait(120); }
    await wait(1300); console.log(`${name.padEnd(9)} ${clicks} click(s), requests at ${requests.join(' and ')} ms: ${await (await fetch(url + '/api/pay/orders')).text()} order(s)`);
  });
}

// ---- three quick presses on +
async function jump() {
  for (const name of ['every', 'latest']) await open('forms', name, async page => {
    for (let i = 0; i < 3; i++) { await page.click('#add'); await wait(60); }
    await wait(700); console.log(`${name.padEnd(7)} the page shows ${(await page.evaluate(() => seen)).join(' > ')}`);
  });
}

const jobs = { guard, errors, complain, twice, jump };
module.exports = { withServer, url, wait };
if (require.main === module) withServer(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } }).catch(e => { console.error(e); process.exitCode = 1; });
