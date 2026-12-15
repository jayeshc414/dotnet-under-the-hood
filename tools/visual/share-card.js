// Renders tools/visual/share-card.html to src/UnderTheHood/wwwroot/og.png (1200x630).
// Usage, from the repository root: node tools/visual/share-card.js
const path = require('path');
const { chromium } = require('playwright');

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1200, height: 630 } });
  await page.goto('file://' + path.join(__dirname, 'share-card.html'));
  await page.evaluate(() => document.fonts.ready);
  const out = path.join(__dirname, '..', '..', 'src', 'UnderTheHood', 'wwwroot', 'og.png');
  await page.locator('.card').screenshot({ path: out });
  await browser.close();
  console.log('Wrote ' + out);
})();
