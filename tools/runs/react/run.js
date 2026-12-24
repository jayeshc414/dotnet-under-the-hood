// Runs behind the lesson "React: components, state and rendering": node run.js cascade|big|keys|batching|identity|pushed
const path = require('path'), fs = require('fs');
const esbuild = require('esbuild');
const babel = require('@babel/core');
const { withPage, median, ms } = require('../browser/lib');

/** The production bundle of src/<entry>, or of a full path. compiled.tsx goes through the React Compiler first. */
function bundle(entry = 'main.tsx', define = '"production"') {
  const compiler = { name: 'react-compiler', setup(build) { build.onLoad({ filter: /compiled\.tsx$/ }, async args => {
    const { code } = await babel.transformAsync(fs.readFileSync(args.path, 'utf8'), { filename: args.path, babelrc: false, configFile: false,
      presets: [[require('@babel/preset-react'), { runtime: 'automatic', development: false }], [require('@babel/preset-typescript')]], plugins: [[require('babel-plugin-react-compiler'), { target: '19' }]] });
    return { contents: code, loader: 'js', resolveDir: path.dirname(args.path) };
  }); } };
  return esbuild.build({ entryPoints: [path.resolve(__dirname, 'src', entry)], bundle: true, write: false, minify: false, format: 'iife', jsx: 'automatic', define: { 'process.env.NODE_ENV': define }, plugins: [compiler], nodePaths: (process.env.NODE_PATH ?? '').split(path.delimiter).filter(Boolean) }).then(r => r.outputFiles[0].text);
}
const open = async (page, js, name) => { page.removeAllListeners('pageerror'); page.on('pageerror', e => { console.error(`${name}: ${e.message}`); process.exit(1); }); await page.setContent('<!doctype html><title>t</title><div id="app"></div>'); await page.addScriptTag({ content: js }); await page.evaluate(n => { show(n); return new Promise(r => setTimeout(r, 50)); }, name); };
/** Runs `act` and returns which component functions ran and how many texts and elements changed on the page. */
const watch = async (page, act) => {
  await page.evaluate(() => { reset(); window.changes = []; window.seen = new MutationObserver(l => changes.push(...l.map(m => m.type))); seen.observe(document.getElementById('app'), { subtree: true, childList: true, characterData: true }); });
  await act(); return page.evaluate(() => new Promise(r => setTimeout(() => { seen.disconnect(); r({ runs: { ...runs }, changes: changes.length }); }, 50)));
};

const letters = () => { const input = document.getElementById('note'), set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set, t = []; for (let i = 0; i < 100; i++) { set.call(input, 'x'.repeat(i % 7 + 1)); const s = performance.now(); input.dispatchEvent(new Event('input', { bubbles: true })); t.push(performance.now() - s); } return t; };
/** 5,000 rows on a processor four times slower: when does it matter? */
async function big(js) {
  await withPage(null, async page => {
    await page.addInitScript(() => { window.rowCount = 5000; }); await page.goto('data:text/html,<title>t</title>');
    for (const name of ['top', 'memo', 'down', 'compiler']) { await page.evaluate(() => { window.rowCount = 5000; }); await open(page, js, name); console.log(`${name.padEnd(9)} one letter: ${ms(median(await page.evaluate(letters)))}`); }
  }, { slow: 4 });
}
async function cascade(js) {
  await withPage(null, async page => {
    for (const name of ['top', 'memo', 'children', 'down', 'compiler']) {
      await open(page, js, name); await page.focus('#note');
      const r = await watch(page, () => page.keyboard.type('a'));
      const times = await page.evaluate(letters);
      console.log(`${name.padEnd(9)} ${Object.values(r.runs).reduce((a, b) => a + b, 0).toString().padStart(4)} components ran ${JSON.stringify(r.runs).padEnd(58)} ${r.changes} DOM changes, ${ms(median(times))}`);
    }
  });
}
async function keys(js) {
  await withPage(null, async page => {
    for (const name of ['byIndex', 'byId']) {
      await open(page, js, name);
      await page.locator('input').nth(0).fill('2'); await page.locator('input').nth(2).fill('5');
      const state = () => page.evaluate(() => [...document.querySelectorAll('li')].map(li => `${li.textContent} ${li.querySelector('input').value}`).join(', '));
      const before = await state(); const r = await watch(page, () => page.click('#remove'));
      console.log(`${name.padEnd(8)} before: ${before}   after removing the first: ${await state()}   (${r.changes} DOM changes)`);
    }
  });
}
async function batching(js) {
  await withPage(null, async page => {
    for (const name of ['three', 'updater', 'later', 'sync']) { await open(page, js, name); const r = await watch(page, () => page.click('#add')); console.log(`${name.padEnd(8)} the button shows ${await page.textContent('#add')}, ${r.runs.Counter} render(s)`); }
  });
}
async function identity(js) {
  await withPage(null, async page => {
    for (const name of ['inside', 'outside']) { await open(page, js, name); await page.focus('#field'); await page.keyboard.type('abc', { delay: 20 }); console.log(`${name.padEnd(8)} typed "abc", the field has "${await page.inputValue('#field')}", focus is on ${await page.evaluate(() => document.activeElement.tagName)}`); }
  });
}
async function pushed(js) {
  await withPage(null, async page => { await open(page, js, 'pushed');
    for (const b of ['push', 'copy']) { const r = await watch(page, () => page.click('#' + b)); console.log(`${b}: ${r.runs.Pushed ?? 0} render(s), the page shows "${await page.textContent('p')}"`); } });
}

const jobs = { cascade, big, keys, batching, identity, pushed };
module.exports = { bundle, watch, open };
if (require.main === module) (async () => { const js = await bundle(); for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](js); } })();
