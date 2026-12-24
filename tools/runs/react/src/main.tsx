import { useState, type ComponentType } from 'react';
import { createRoot } from 'react-dom/client';
import { flushSync } from 'react-dom';
import { counted, reset, runs } from './count';
import * as cascade from './cascade';
import { HeaderView, ListView, NoteView, PageView, RowView } from './compiled';

const rows: cascade.Order[] = Array.from({ length: (window as { rowCount?: number }).rowCount ?? 200 }, (_, i) => ({ id: `o${i}`, customer: `Customer ${i % 40}`, total: i * 1.5 }));
const C = { Header: counted('Header', HeaderView), Note: counted('Note', NoteView), List: counted('List', ListView), Row: counted('Row', RowView), Page: counted('Page', PageView) };
const Compiled = () => <C.Page rows={rows} Header={C.Header} Note={C.Note} List={C.List} Row={C.Row} />;

// ---- keys: three lines with a quantity each, the first one is removed
type Line = { id: string; name: string };
const start: Line[] = [{ id: 'k', name: 'Kettle' }, { id: 'l', name: 'Lamp' }, { id: 'r', name: 'Rug' }];
function LineRow({ line }: { line: Line }) { const [quantity, setQuantity] = useState('1'); return <li><span>{line.name}</span><input value={quantity} onChange={e => setQuantity(e.target.value)} /></li>; }
const list = (key: (line: Line, index: number) => string | number) => () => { const [lines, setLines] = useState(start); return <><button id="remove" onClick={() => setLines(lines.slice(1))}>Remove the first</button><ul>{lines.map((l, i) => <LineRow key={key(l, i)} line={l} />)}</ul></>; };

// ---- batching: what three calls of a setter do
const counter = (change: (count: number, set: (v: number | ((c: number) => number)) => void) => void | Promise<void>) => counted('Counter', () => { const [count, setCount] = useState(0); return <button id="add" onClick={() => void change(count, setCount)}>{count}</button>; });

// ---- identity: a component that is defined inside another one
function Inside() { const [text, setText] = useState(''); const Field = () => <input id="field" value={text} onChange={e => setText(e.target.value)} />; return <Field />; }
function Field({ value, onChange }: { value: string; onChange: (v: string) => void }) { return <input id="field" value={value} onChange={e => onChange(e.target.value)} />; }
function Outside() { const [text, setText] = useState(''); return <Field value={text} onChange={setText} />; }

// ---- the same array, changed in place
const Pushed = counted('Pushed', () => { const [items, setItems] = useState(['kettle']); return <><button id="push" onClick={() => { items.push('lamp'); setItems(items); }}>push</button><button id="copy" onClick={() => setItems([...items, 'rug'])}>copy</button><p>{items.join(', ')}</p></>; });

const pages: Record<string, ComponentType> = {
  top: cascade.Top, memo: cascade.WithMemo, down: cascade.Down, children: cascade.Children, compiler: Compiled,
  byIndex: list((_, i) => i), byId: list(l => l.id),
  three: counter((c, set) => { set(c + 1); set(c + 1); set(c + 1); }),
  updater: counter((_, set) => { set(c => c + 1); set(c => c + 1); set(c => c + 1); }),
  later: counter(async (_, set) => { await null; set(c => c + 1); set(c => c + 1); }),
  sync: counter((_, set) => { flushSync(() => set(c => c + 1)); flushSync(() => set(c => c + 1)); }),
  inside: Inside, outside: Outside, pushed: Pushed
};
Object.assign(window, { runs, reset, show: (name: string) => { const Page = pages[name]; createRoot(document.getElementById('app')!).render(<Page />); } });
