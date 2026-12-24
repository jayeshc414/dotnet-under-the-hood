// Runs behind the lesson "TypeScript for C# developers": node run.js erase|crash|shapes|narrow|any|edge|index|bundler|enum|openapi
const { execFileSync } = require('child_process');
const fs = require('fs'), os = require('os'), path = require('path'), zlib = require('zlib');
const bin = name => { const file = require.resolve(`${name}/package.json`); const b = require(file).bin; return path.join(path.dirname(file), typeof b === 'string' ? b : b[name === 'typescript' ? 'tsc' : name]); };
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'uth-ts-'));
const modules = path.dirname(path.dirname(require.resolve('zod/package.json')));
fs.symlinkSync(modules, path.join(dir, 'node_modules'));

/** Compiles one file with the current defaults and returns the messages and the JavaScript. */
function tsc(name, code, ...flags) {
  const file = path.join(dir, name + '.ts'); fs.writeFileSync(file, code);
  let messages = '';
  try { execFileSync(bin('typescript'), ['--outDir', path.join(dir, 'out'), '--rootDir', dir, '--target', 'es2024', '--module', 'esnext', '--moduleResolution', 'bundler', '--lib', 'es2024,dom', '--pretty', 'false', '--types', '', ...flags, file], { cwd: dir, encoding: 'utf8', stdio: 'pipe' }); } catch (e) { messages = (e.stdout + e.stderr).trim(); }
  const js = path.join(dir, 'out', name + '.js');
  return { messages, js: fs.existsSync(js) ? fs.readFileSync(js, 'utf8') : '' };
}
const say = (title, r) => console.log(`-- ${title}\n${r.messages || 'no errors'}`);
const order = `interface Order { id: string; total: number }\n`;

function erase() {
  const code = `${order}export async function load(url: string): Promise<void> {\n  const response: Response = await fetch(url);\n  const order = (await response.json()) as Order;\n  console.log(order.total.toFixed(2));\n}\n`;
  const r = tsc('erase', code); say('compiled', r); console.log(r.js);
}

function crash() {
  const r = tsc('crash', `${order}const order = JSON.parse('{"id":"7","total":null}') as Order;\ntry { console.log(order.total.toFixed(2)); } catch (e) { console.log(String(e)); }\n`);
  say('compiled', r); execFileSync('node', ['--input-type=module', '-e', r.js], { stdio: 'inherit' });
}

function shapes() {
  const types = `class Order { constructor(public id: string, public total: number) {} }\nclass Invoice { constructor(public id: string, public total: number, public due: string) {} }\nclass Customer { constructor(public id: string, public name: string) {} }\nfunction refund(order: Order) {}\n`;
  say('refund(new Invoice(…))', tsc('s1', types + `refund(new Invoice('1', 84, 'today'));`));
  say('refund(new Customer(…))', tsc('s2', types + `refund(new Customer('1', 'Ada'));`));
  say('refund({ id, total })', tsc('s3', types + `refund({ id: '1', total: 84 });`));
  say('a literal with a typing mistake', tsc('s4', types + `refund({ id: '1', total: 84, totl: 85 });`));
  const ids = `type OrderId = string;\ntype CustomerId = string;\nfunction cancel(id: OrderId) {}\nconst customer: CustomerId = 'c-7';\ncancel(customer);\n`;
  say('two names for string', tsc('s5', ids));
  say('two brands', tsc('s6', ids.replace('type OrderId = string;', "type OrderId = string & { readonly brand: 'OrderId' };").replace('type CustomerId = string;', "type CustomerId = string & { readonly brand: 'CustomerId' };").replace("'c-7'", "'c-7' as CustomerId")));
}

function narrow() {
  const state = more => `${order}type State =\n  | { kind: 'loading' }\n  | { kind: 'failed'; message: string }\n  | { kind: 'done'; orders: Order[] }${more};\n`;
  say('before any check', tsc('n1', state('') + `export function view(s: State) { return s.orders.length; }`));
  const view = `export function view(s: State): string {\n  if (s.kind === 'loading') return 'Please wait';\n  if (s.kind === 'failed') return s.message;\n  return \`\${s.orders.length} orders\`;\n}\n`;
  say('with the checks', tsc('n2', state('') + view));
  say("with a fourth state, 'cancelled'", tsc('n3', state(`\n  | { kind: 'cancelled' }`) + view));
  say('a switch that ends in never', tsc('n4', state(`\n  | { kind: 'cancelled' }`) + `export function view(s: State): string {\n  switch (s.kind) {\n    case 'loading': return 'Please wait';\n    case 'failed': return s.message;\n    case 'done': return \`\${s.orders.length} orders\`;\n    default: { const missing: never = s; return missing; }\n  }\n}\n`));
}

function any() {
  const body = t => `const data: ${t} = JSON.parse('{"id":"7"}');\nconsole.log(data.totl.toFixed(2));\nconst n: number = data;\ndata.whatever();\n`;
  say('any', tsc('a1', body('any'))); say('unknown', tsc('a2', body('unknown')));
  say('unknown, checked', tsc('a3', `const data: unknown = JSON.parse('{"id":"7"}');\nif (typeof data === 'object' && data !== null && 'id' in data && typeof data.id === 'string') console.log(data.id.toUpperCase());\n`));
}

function edge() {
  const z = require('zod');
  const Order = z.object({ id: z.string(), total: z.number(), status: z.enum(['open', 'paid']) });
  const r = Order.safeParse(JSON.parse('{"id":7,"total":null,"status":"payed"}'));
  for (const i of r.error.issues) console.log(`${i.path.join('.')}: ${i.message}`);
  say('the type comes out of the schema', tsc('e1', `import * as z from 'zod';\nconst Order = z.object({ id: z.string(), total: z.number() });\ntype Order = z.infer<typeof Order>;\nconst order: Order = { id: '7', total: 'much' };\n`));
  const orders = Array.from({ length: 1000 }, (_, i) => ({ id: String(i), total: i / 4, status: i % 2 ? 'open' : 'paid' })), text = JSON.stringify(orders), List = z.array(Order);
  const time = f => { const t = []; for (let i = 0; i < 300; i++) { const s = performance.now(); f(); t.push(performance.now() - s); } return t.sort((a, b) => a - b)[150]; };
  console.log(`1,000 orders: JSON.parse ${time(() => JSON.parse(text)).toFixed(2)} ms, checking them ${time(() => List.parse(orders)).toFixed(2)} ms`);
  const size = code => { const out = require('esbuild').buildSync({ stdin: { contents: code, resolveDir: dir }, bundle: true, minify: true, write: false, format: 'esm' }).outputFiles[0].contents; return `${(zlib.gzipSync(out, { level: 9 }).length / 1024).toFixed(1)} KB with gzip`; };
  console.log('zod in the bundle:     ', size(`import * as z from 'zod'; export const O = z.object({ id: z.string(), total: z.number() });`));
  console.log('zod/mini in the bundle:', size(`import * as z from 'zod/mini'; export const O = z.object({ id: z.string(), total: z.number() });`));
}

function index() {
  const code = `${order}const orders: Order[] = [];\nconst first = orders[0];\nconsole.log(first.id);\n`;
  say('orders[0].id of an empty list', tsc('i1', code)); say('with noUncheckedIndexedAccess', tsc('i2', code, '--noUncheckedIndexedAccess'));
}

function bundler() {
  const code = `const total: number = 'eighty-four';\nconsole.log(total);\n`;
  say('tsc', tsc('b1', code));
  console.log('-- esbuild, as in a Vite build\n' + require('esbuild').transformSync(code, { loader: 'ts' }).code.trim());
}

function enums() {
  const e = tsc('u1', `export enum Status { Open, Paid }\nexport const s: Status = Status.Paid;\n`), u = tsc('u2', `export type Status = 'open' | 'paid';\nexport const s: Status = 'paid';\n`);
  console.log(`-- enum\n${e.js.trim()}\n-- union\n${u.js.trim()}`);
}

/** The API of tools/runs/frontend describes itself, openapi-typescript makes types of it, tsc checks a page against them. */
function openapi() {
  const api = (...args) => execFileSync('dotnet', ['run', '-c', 'Release', '--project', path.join(__dirname, '../frontend'), '--', 'openapi', ...args], { encoding: 'utf8' });
  for (const version of [[], ['strict'], ['strict', 'renamed']]) {
    const doc = api(...version); const json = path.join(dir, 'openapi.json'); fs.writeFileSync(json, doc.slice(doc.indexOf('{')));
    const out = path.join(dir, 'api.ts');
    const tool = process.env.OPENAPI_TYPESCRIPT ? ['node', process.env.OPENAPI_TYPESCRIPT] : ['npx', '--yes', 'openapi-typescript@7'];
    execFileSync(tool[0], [...tool.slice(1), json, '-o', out], { stdio: 'pipe' });
    const types = fs.readFileSync(out, 'utf8'); console.log(`-- ${version.join(', ') || 'as it comes'}\n` + types.slice(types.indexOf('schemas: {'), types.indexOf('responses: never')).trim());
    say('the page', tsc('page', `import type { components } from './api';\ntype Order = components['schemas']['Order'];\nexport const line = (order: Order) => \`\${order.id}: \${order.total.toFixed(2)}\`;\n`));
  }
}

const jobs = { erase, crash, shapes, narrow, any, edge, index, bundler, enum: enums, openapi };
try { for (const j of process.argv.length > 2 ? process.argv.slice(2) : Object.keys(jobs)) { console.log(`== ${j}`); jobs[j](); } } finally { fs.rmSync(dir, { recursive: true }); }
