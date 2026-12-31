// The same page, opened in browsers in different places: somebody picks 5 October. TZ=Europe/Berlin afar days-server has to be running.
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
for (const timezoneId of ['Europe/Berlin', 'Europe/London', 'America/New_York', 'Europe/Helsinki', 'Asia/Kolkata', 'Australia/Sydney']) {
  const page = await (await browser.newContext({ timezoneId })).newPage(); await page.goto('http://localhost:9300/'); await page.fill('#day', '2026-10-05');
  const [sent, kept, better, today] = await page.evaluate(async () => {
    const text = document.querySelector('#day').value, [y, m, d] = text.split('-').map(Number), picked = new Date(y, m - 1, d);       // what most date pickers hand over
    const post = async (path, value) => (await fetch(path, { method: 'POST', body: JSON.stringify({ deliveryDate: value }) })).text();
    return [JSON.stringify(picked), await post('/orders', picked), await post('/better', text), new Date(y, m - 1, d, 4, 0).toISOString().slice(0, 10)];
  });
  console.log(`${timezoneId.padEnd(18)} picks 2026-10-05, sends ${sent}, kept ${kept}${kept === '2026-10-05' ? '' : '  <- a day early'}; as a day ${better}; "today" at four in the morning ${today}`);
}
await browser.close();
