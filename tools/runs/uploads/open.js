// Opens the uploaded picture in six ways and looks whether its script has run. With "send": a page sends files of 20, 31 and 60 MB.
const { chromium } = require('playwright');
(async () => {
  const [shop, other] = process.argv.slice(2);
  const browser = await chromium.launch(), context = await browser.newContext(), page = await context.newPage();
  if (shop === 'send') {
    await page.goto(other + 'memory');
    for (const mb of [20, 31, 60]) {
      const seen = await page.evaluate(async mb => { try { const r = await fetch('/files', { method: 'PUT', body: new Blob([new Uint8Array(mb * 1e6)]) }); return String(r.status); } catch (e) { return `${e.name}: ${e.message}`; } }, mb);
      console.log(`  ${mb} MB, fetch in a browser: ${seen}`);
    }
    return browser.close();
  }
  await page.goto(shop + '/login');
  const look = async (what, url) => {
    try { await page.goto(url); console.log(`  ${what}: ${await page.evaluate(() => { const t = document.documentElement.getAttribute('data-took'); return t ? 'the script ran and read ' + t : 'no script'; })}`); }
    catch (e) { console.log(`  ${what}: ${/Download is starting/.test(e.message) ? 'saved as a file, not opened' : e.message.split('\n')[0]}`); }
  };
  await look('opened by its address', shop + '/plain/logo.svg');
  await look('inside <img>', shop + '/page');
  await look('Content-Disposition: attachment', shop + '/download/logo.svg');
  await look('Content-Security-Policy: sandbox', shop + '/csp/logo.svg');
  await look('sent as image/png', shop + '/notpng/photo.png');
  await look('from another host', other + '/plain/logo.svg');
  await browser.close();
})();
