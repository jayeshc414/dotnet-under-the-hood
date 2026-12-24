// Runs behind the lesson "CSS: the cascade, flexbox and grid": node css.js cascade|box|flex|minwidth|grid|stack|container
const { withPage } = require('./lib');
const boxes = page => page.evaluate(() => [...document.querySelectorAll('[data-b]')].map(e => { const r = e.getBoundingClientRect(); return { b: e.dataset.b, x: +r.x.toFixed(2), y: +r.y.toFixed(2), w: +r.width.toFixed(2), h: +r.height.toFixed(2) }; }));

// ---- which colour does the button get, as the rules that lose are taken away one by one
async function cascade() {
  const rules = {
    'button { background: white }                    0,0,1': 'button { background: white }',
    '.btn-primary { background: green }              0,1,0': '.btn-primary { background: green }',
    '.card .btn { background: grey }                 0,2,0': '.card .btn { background: grey }',
    '#pay { background: navy }                       1,0,0': '#pay { background: navy }',
  };
  const html = css => `<!doctype html><style>${css}</style><div class="card"><button id="pay" class="btn btn-primary">Pay</button></div>`;
  const bg = page => page.evaluate(() => getComputedStyle(document.querySelector('button')).backgroundColor);
  const list = Object.values(rules);
  for (let n = 1; n <= list.length; n++) await withPage(html(list.slice(0, n).join('\n')), async p => console.log(`first ${n} rules: ${await bg(p)}`));
  await withPage(html(list.slice(0, 3).reverse().join('\n')), async p => console.log('the same three, other way round:', await bg(p)));
  await withPage(html('.card .btn { background: grey } .btn-primary { background: green }'), async p => console.log('.card .btn before .btn-primary:', await bg(p)));
  await withPage(html('.btn { background: grey } .btn-primary { background: green }'), async p => console.log('.btn before .btn-primary:', await bg(p)));
  await withPage(html('.btn-primary { background: green } .btn { background: grey }'), async p => console.log('.btn after .btn-primary:', await bg(p)));
  await withPage(html(':where(.card) .btn { background: grey } .btn-primary { background: green }'), async p => console.log(':where(.card) .btn before .btn-primary:', await bg(p)));
  await withPage(html('@layer base, theme; @layer theme { .btn-primary { background: green } } @layer base { #pay.btn { background: grey } }'), async p => console.log('#pay.btn in layer base, .btn-primary in layer theme:', await bg(p)));
  await withPage(html('@layer base { #pay.btn { background: grey } } .btn-primary { background: green }'), async p => console.log('#pay.btn in a layer, .btn-primary outside:', await bg(p)));
  await withPage(html('.btn-primary { background: green !important } #pay { background: grey }'), async p => console.log('!important on .btn-primary against #pay:', await bg(p)));
}

// ---- a box with width 300, padding 24, border 2
async function box() {
  for (const sizing of ['content-box', 'border-box']) await withPage(`<!doctype html><style>.p{width:300px} .c{box-sizing:${sizing};width:100%;padding:24px;border:2px solid}</style><div class="p" data-b="parent"><div class="c" data-b="card">Card</div></div>`, async p => console.log(sizing, JSON.stringify(await boxes(p))));
}

// ---- three flex items at several container widths; the model in the course must give the same widths
async function flex() {
  const variants = {
    'logo 120, search 1 1 200, account 0 0 100': ['0 0 120px', '1 1 200px', '0 0 100px'],
    'flex: 1 on all, content 60/120/240': ['1', '1', '1'],
    'flex: auto on all, content 60/120/240': ['auto', 'auto', 'auto'],
    'flex: 0 1 auto on all, content 60/120/240': ['0 1 auto', '0 1 auto', '0 1 auto'],
    'flex: 0 1 300px / 0 2 300px / 0 0 100px': ['0 1 300px', '0 2 300px', '0 0 100px'],
  };
  const content = [60, 120, 240];
  for (const [name, f] of Object.entries(variants)) {
    const cells = f.map((v, i) => `<div data-b="${i}" style="flex:${v};height:20px${name.includes('content') ? '' : ';min-width:0'}">${name.includes('content') ? `<i style="display:block;width:${content[i]}px"></i>` : ''}</div>`).join('');
    const widths = [300, 400, 500, 600, 700, 800, 900];
    await withPage(`<!doctype html>${widths.map(w => `<section style="display:flex;gap:10px;width:${w}px">${cells}</section>`).join('')}`, async p => {
      const b = await boxes(p);
      console.log(name); widths.forEach((w, i) => console.log(`  ${w}: ${b.slice(i * 3, i * 3 + 3).map(x => x.w).join(' + ')}`));
    });
  }
}

// ---- a long file name in a flex row: the ellipsis is on the name, the row's item around it is what has to shrink
async function minwidth() {
  const row = css => `<!doctype html><style>body{margin:0;font:16px sans-serif}.row{display:flex;gap:8px;width:320px}.icon{flex:0 0 32px;height:32px}.info{flex:1;${css}}
    .name{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.btn{flex:0 0 72px}</style>
    <div class="row" data-b="row"><div class="icon" data-b="icon"></div><div class="info" data-b="info"><div class="name">invoice-2026-12-24-approved-by-finance-final.pdf</div></div><div class="btn" data-b="button">Open</div></div>`;
  for (const css of ['', 'min-width:0;']) await withPage(row(css), async p => {
    const b = await boxes(p); const scroll = await p.evaluate(() => document.querySelector('.row').scrollWidth);
    console.log(`.info { flex: 1; ${css} }`.padEnd(32), b.map(x => `${x.b} ${x.x} to ${+(x.x + x.w).toFixed(1)}`).join('  '), '  the row needs', scroll, 'of 320');
  });
}

// ---- repeat(auto-fit, minmax(220px, 1fr)): columns and their width for each container width
async function grid() {
  for (const kind of ['auto-fit', 'auto-fill']) for (const n of [6, 2]) {
    const widths = [240, 320, 460, 480, 700, 720, 960, 1200];
    await withPage(`<!doctype html>${widths.map(w => `<section style="display:grid;gap:16px;width:${w}px;grid-template-columns:repeat(${kind},minmax(220px,1fr))">${Array.from({ length: n }, () => `<div data-b="c" style="height:20px"></div>`).join('')}</section>`).join('')}`, async p => {
      const b = await boxes(p);
      console.log(`${kind}, ${n} cards: ` + widths.map((w, i) => { const row = b.slice(i * n, i * n + n); const cols = row.filter(x => x.y === row[0].y).length; return `${w}: ${cols} x ${row[0].w}`; }).join('   '));
    });
  }
}

// ---- z-index 9999 inside a header that is its own stacking context
async function stack() {
  const page = (header, extra = '') => `<!doctype html><style>*{margin:0} header{position:relative;height:50px;${header}} .menu{position:absolute;top:40px;left:20px;width:200px;height:150px;background:#eee;z-index:9999} main{position:relative;z-index:2;height:400px;background:#fff}</style><header><div class="menu" id="menu" ${extra}>Menu</div></header><main id="main">Page</main>`;
  const top = p => p.evaluate(() => document.elementFromPoint(100, 120)?.id);
  await withPage(page(''), async p => console.log('header without z-index:            on top', await top(p)));
  await withPage(page('z-index:1'), async p => console.log('header z-index: 1:                 on top', await top(p)));
  await withPage(page('transform:translateY(0)'), async p => console.log('header with transform:             on top', await top(p)));
  await withPage(page('opacity:.99'), async p => console.log('header with opacity .99:           on top', await top(p)));
  await withPage(page('z-index:3'), async p => console.log('header z-index: 3:                 on top', await top(p)));
  await withPage(page('z-index:1', 'popover'), async p => { await p.evaluate(() => { const m = document.getElementById('menu'); m.showPopover(); }); console.log('header z-index: 1, menu a popover:', 'on top', await p.evaluate(() => { const r = document.getElementById('menu').getBoundingClientRect(); return document.elementFromPoint(r.x + 5, r.y + 60)?.id + ` at ${r.x},${r.y}`; })); });
}

// ---- the same card in a wide and a narrow column: a media query against a container query
async function container() {
  const card = '<div class="slot"><div class="card"><div class="pic" data-b="pic"></div><div class="txt" data-b="text">Blue kettle</div></div></div>';
  for (const [name, css] of [['media', '@media (min-width: 900px) { .card { flex-direction: row } }'], ['container', '.slot { container-type: inline-size } @container (min-width: 400px) { .card { flex-direction: row } }']])
    await withPage(`<!doctype html><style>*{margin:0;box-sizing:border-box}.page{display:grid;grid-template-columns:1fr 260px;gap:20px;width:1200px}.card{display:flex;flex-direction:column}.pic{width:160px;height:120px}.txt{width:160px}${css}</style><div class="page">${card}${card}</div>`, async p => {
      const b = await boxes(p); const shape = (pic, txt) => (txt.x > pic.x + 10 ? 'side by side' : 'one below the other');
      console.log(`${name.padEnd(10)} wide column: ${shape(b[0], b[1])}   narrow column: ${shape(b[2], b[3])}`);
    });
}

const jobs = { cascade, box, flex, minwidth, grid, stack, container };
(async () => { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); await jobs[j](); } })();
