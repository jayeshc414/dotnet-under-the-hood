// Runs behind the lesson "HTML and accessibility": node accessibility.js button|axe|form|dialog|skip
const fs = require('fs');
const { withPage } = require('./lib');

/** What assistive technology is given: role, name, description and states of every node that is not ignored. */
async function tree(cdp) {
  const { nodes } = await cdp.send('Accessibility.getFullAXTree');
  return nodes.filter(n => !n.ignored).map(n => ({
    role: n.role?.value, name: n.name?.value ?? '', description: n.description?.value ?? '',
    states: Object.fromEntries((n.properties ?? []).map(p => [p.name, p.value.value])),
  }));
}
const line = n => `${n.role} "${n.name}"${n.description ? ` description "${n.description}"` : ''} ${JSON.stringify(n.states)}`;

// ---- three things that look like the same button
async function button() {
  const kinds = {
    'div': '<div id="b" class="btn" onclick="n++">Save</div>',
    'div, role, tabindex': '<div id="b" class="btn" role="button" tabindex="0" onclick="n++">Save</div>',
    'button': '<button id="b" type="button" class="btn" onclick="n++">Save</button>',
    'button, disabled': '<button id="b" type="button" class="btn" disabled onclick="n++">Save</button>',
  };
  for (const [kind, html] of Object.entries(kinds)) await withPage(`<!doctype html><title>t</title><script>var n = 0</script><a href="#">Orders</a> ${html}`, async (page, cdp) => {
    const count = () => page.evaluate(() => { const v = n; n = 0; return v; });
    await page.mouse.click(...await page.evaluate(() => { const r = document.getElementById('b').getBoundingClientRect(); return [r.x + 5, r.y + 5]; }));
    const mouse = await count();
    await page.evaluate(() => { document.activeElement.blur(); getSelection().removeAllRanges(); });
    await page.locator('a').focus();
    await page.keyboard.press('Tab');
    const reached = await page.evaluate(() => document.activeElement.id === 'b');
    await page.evaluate(() => document.getElementById('b').focus());
    await page.keyboard.press('Enter'); const enter = await count();
    await page.keyboard.press('Space'); const space = await count();
    const hit = (await tree(cdp)).filter(n => n.name === 'Save' && n.role !== 'InlineTextBox');
    console.log(`${kind.padEnd(22)} mouse ${mouse}  Tab reaches it ${reached}  Enter ${enter}  Space ${space}   ${hit.map(line).join(' | ')}`);
  });
}

// ---- twelve planted faults and what axe-core says
const faults = [
  ['html', 'the page has no language'], ['f2', 'a picture without alt'], ['f3', 'a heading level is skipped'], ['f4', 'a field without a label'],
  ['f5', 'light grey text on white'], ['f6', 'an icon button without a name'],
  ['f7', 'an alt text that says IMG_2041.jpg'], ['f8', 'a div that acts as a button'], ['f9', 'a link that says "Click here"'],
  ['f10', 'a placeholder in place of a label'], ['f11', 'no visible focus'], ['f12', 'an error message its field does not know'],
];
const checkout = `<!doctype html><html><head><title>Checkout</title><style>
  body { font: 16px sans-serif; background: #fff } #f5 { color: #aaaaaa } .btn { display: inline-block; padding: 8px 16px; background: #1b4f43; color: #fff; cursor: pointer }
  #f11:focus { outline: none } .error { color: #a4262c }</style></head><body>
  <header><img id="f2" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=" width="80" height="30"></header>
  <main><h1>Checkout</h1>
    <h4 id="f3">Delivery</h4>
    <div>Postcode</div><input id="f4" name="zip">
    <p id="f5">Delivery takes 2 days.</p>
    <button id="f6" type="button"><svg width="16" height="16"><path d="M2 2 L14 14"/></svg></button>
    <h2>Payment</h2>
    <img id="f7" alt="IMG_2041.jpg" src="data:image/gif;base64,R0lGODlhAQABAAAAACw=" width="80" height="50">
    <p>Read our terms. <a id="f9" href="/terms">Click here</a></p>
    <input id="f10" name="card" placeholder="Card number">
    <label>Name on the card <input id="f11" name="holder"></label>
    <label for="email">Email</label> <input id="email" name="email" value="jo@"> <span id="f12" class="error">Not an email address</span>
    <div id="f8" class="btn" onclick="pay()">Pay now</div>
  </main></body></html>`;
async function axe() {
  await withPage(checkout, async page => {
    await page.addScriptTag({ content: fs.readFileSync(require.resolve('axe-core/axe.min.js'), 'utf8') });
    const r = await page.evaluate(async () => {
      const r = await axe.run();
      const pick = l => l.map(v => ({ id: v.id, impact: v.impact, tags: v.tags.filter(t => /wcag\d|best/.test(t)), at: v.nodes.map(n => n.target.join(' ')) }));
      return { version: axe.version, violations: pick(r.violations), incomplete: pick(r.incomplete), passes: r.passes.length };
    });
    console.log(`axe-core ${r.version}: ${r.violations.length} rules broken, ${r.incomplete.length} to check by hand, ${r.passes} passed`);
    for (const v of r.violations) console.log(`  ${v.id} (${v.impact}, ${v.tags.join(' ')}) at ${v.at.join(', ')}`);
    for (const v of r.incomplete) console.log(`  ? ${v.id} at ${v.at.join(', ')}`);
    let found = 0;
    for (const [id, what] of faults) { const by = r.violations.filter(v => v.at.some(a => a === id || a === '#' + id || a.includes('#' + id))); found += by.length > 0 ? 1 : 0; console.log(`${by.length ? 'found ' : 'missed'}  ${what}${by.length ? `  (${by.map(v => v.id).join(', ')})` : ''}`); }
    console.log(`${found} of ${faults.length} faults found`);
  });
}

// ---- a field with an error, before and after the two are connected
async function form() {
  const variants = {
    'red text next to it': '<label for="e">Email</label> <input id="e" type="email" value="jo@"> <span class="error">Enter an address like name@example.com</span>',
    'connected': '<label for="e">Email</label> <input id="e" type="email" value="jo@" aria-invalid="true" aria-describedby="m"> <span id="m" class="error">Enter an address like name@example.com</span>',
    'placeholder only': '<input id="e" type="email" placeholder="Email" value="jo@">',
    'no label': '<div>Email</div><input id="e" type="email" value="jo@">',
  };
  for (const [kind, html] of Object.entries(variants)) await withPage(`<!doctype html><title>t</title><form>${html}</form>`, async (page, cdp) => {
    const n = (await tree(cdp)).find(x => x.role === 'textbox');
    console.log(`${kind.padEnd(20)} ${line(n)}`);
  });
}

// ---- where the focus goes while a dialog is open
async function dialog() {
  const behind = '<a href="#1">Orders</a> <button type="button" id="open">Edit</button> <button type="button" id="del" onclick="deleted = true">Delete account</button>';
  const variants = {
    'div overlay': `${behind}<div id="d" hidden style="position:fixed;inset:60px;background:#fff;border:1px solid"><h2>Edit address</h2><input aria-label="Street"> <button type="button">Save</button></div>
      <script>document.getElementById('open').onclick = () => document.getElementById('d').hidden = false</script>`,
    '<dialog>': `${behind}<dialog id="d"><h2>Edit address</h2><input aria-label="Street"> <button type="button">Save</button></dialog>
      <script>document.getElementById('open').onclick = () => document.getElementById('d').showModal()</script>`,
  };
  for (const [kind, html] of Object.entries(variants)) await withPage(`<!doctype html><title>t</title>${html}`, async (page, cdp) => {
    const at = () => page.evaluate(() => { const e = document.activeElement; return e === document.body ? '(page)' : e.getAttribute('aria-label') || e.textContent.trim() || e.tagName; });
    await page.locator('#open').focus(); await page.keyboard.press('Enter');
    const stops = [await at()];
    for (let i = 0; i < 5; i++) { await page.keyboard.press('Tab'); stops.push(await at()); }
    const heard = (await tree(cdp)).filter(n => ['link', 'button', 'textbox', 'dialog'].includes(n.role)).map(n => `${n.role} "${n.name}"`);
    await page.keyboard.press('Escape');
    const open = await page.evaluate(() => { const d = document.getElementById('d'); return d.open ?? !d.hidden; });
    console.log(`${kind}\n  focus after opening, then after each Tab: ${stops.join(' > ')}\n  in the accessibility tree: ${heard.join(', ')}\n  after Escape: ${open ? 'still open' : 'closed'}, focus on ${await at()}`);
  });
}

// ---- how many times Tab before the main content, with 40 links in the menu
async function skip() {
  const menu = `<nav>${Array.from({ length: 40 }, (_, i) => `<a href="#p${i}">Page ${i}</a>`).join(' ')}</nav>`;
  for (const [kind, first] of [['without a skip link', ''], ['with one', '<a href="#main">Skip to content</a>']]) await withPage(`<!doctype html><title>t</title>${first}${menu}<main id="main" tabindex="-1"><h1>Orders</h1><button type="button" id="new">New order</button></main>`, async page => {
    let keys = 0;
    while (keys < 100 && !await page.evaluate(() => document.activeElement.id === 'new')) {
      await page.keyboard.press('Tab'); keys++;
      if (await page.evaluate(() => document.activeElement.textContent === 'Skip to content')) { await page.keyboard.press('Enter'); keys++; }
    }
    console.log(`${kind.padEnd(20)} ${keys} key presses to the first button of the page`);
  });
}

const jobs = { button, axe, form, dialog, skip };
(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } })();
