// Visual regression screenshots for Under the Hood .NET.
//
// Takes a fixed set of screenshots of a running copy of the site, so a change can be compared
// by eye (or with an image diff tool) against the last committed set.
//
// Usage, from the repository root, with the site served at <base> (see README, "Visual checks"):
//   node tools/visual/screens.js [base] [outDir]
// Defaults: base http://localhost:8088/dotnet-under-the-hood/, outDir artifacts/visual (ignored by git).
// Motion is paused through the site's own setting, so the shots are repeatable.
// It exits with an error if a page throws, scrolls sideways or crops the diagram at any size.
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright');

const base = process.argv[2] || 'http://localhost:8088/dotnet-under-the-hood/';
const out = process.argv[3] || path.join('artifacts', 'visual');

const sizes = [[1440, 900], [1024, 768], [820, 992], [390, 844], [360, 740]];
const pages = [
  ['home', '#/'],
  ['lesson-step', '#/boxing/2'],
  ['lesson-tall-scene', '#/clr-basics/8'],
  ['lesson-recap', '#/boxing/recap'],
  ['module', '#/module/clr'],
  ['glossary', '#/glossary'],
  ['progress', '#/progress'],
  ['about', '#/about'],
];

(async () => {
  fs.mkdirSync(out, { recursive: true });
  const browser = await chromium.launch();
  const errors = [];
  let count = 0;
  for (const theme of ['light', 'dark']) {
    for (const [w, h] of sizes) {
      const context = await browser.newContext({ viewport: { width: w, height: h }, hasTouch: w < 900, reducedMotion: 'reduce' });
      await context.addInitScript(t => {
        localStorage.setItem('uth.theme', t);
        localStorage.setItem('uth.paused', '1');
      }, theme);
      const page = await context.newPage();
      page.on('pageerror', e => errors.push(`${theme} ${w}x${h}: ${e}`));
      for (const [name, hash] of pages) {
        await page.goto(base + hash);
        await page.waitForSelector('main', { timeout: 20000 });
        await page.waitForTimeout(900);
        await page.screenshot({ path: path.join(out, `${name}-${w}x${h}-${theme}.png`) });
        const wide = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
        if (wide > 0) errors.push(`${theme} ${w}x${h} ${hash}: scrolls sideways by ${wide}px`);
        const cut = await page.evaluate(() => {
          const svg = document.querySelector('.stage .diagram-scroll svg');
          if (!svg) return 0;
          const box = svg.parentElement.getBoundingClientRect();   // .diagram-scroll clips what overflows
          const parts = [...svg.querySelectorAll('g.grid > *, g.nodes > *, g.tags > *')]
            .map(e => e.getBoundingClientRect()).filter(r => r.width > 0);
          return Math.round(Math.max(0, ...parts.map(r => Math.max(r.bottom - box.bottom, r.right - box.right))));
        });
        if (cut > 2) errors.push(`${theme} ${w}x${h} ${hash}: diagram cut off by ${cut}px`);
        count++;
      }
      await context.close();
    }
  }
  await browser.close();
  console.log(`Wrote ${count} screenshots to ${out}`);
  if (errors.length) {
    console.error('Problems:\n' + errors.join('\n'));
    process.exitCode = 1;
  }
})();
