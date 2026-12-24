// One letter typed into a filter above 200 orders, in four versions of the same page.
import { memo, useState, type ReactNode } from 'react';
import { counted } from './count';

export type Order = { id: string; customer: string; total: number };
const orders: Order[] = Array.from({ length: (window as { rowCount?: number }).rowCount ?? 200 }, (_, i) => ({ id: `o${i}`, customer: `Customer ${i % 40}`, total: i * 1.5 }));

const Header = counted('Header', () => <header><h1>Orders</h1></header>);
const Row = counted('Row', ({ order }: { order: Order }) => <tr><td>{order.id}</td><td>{order.customer}</td><td>{order.total.toFixed(2)}</td></tr>);
const MemoRow = memo(Row);
const List = counted('List', ({ rows, Line }: { rows: Order[]; Line: typeof Row }) => <table><tbody>{rows.map(o => <Line key={o.id} order={o} />)}</tbody></table>);
const Note = counted('Note', ({ value, onChange }: { value: string; onChange: (v: string) => void }) => <p><input id="note" value={value} onChange={e => onChange(e.target.value)} /> {value.length} letters</p>);

/** The state lives at the top, so everything below runs again. */
export const Top = counted('Page', () => { const [note, setNote] = useState(''); return <><Header /><Note value={note} onChange={setNote} /><List rows={orders} Line={Row} /></>; });
/** The same with memo around a row. */
export const WithMemo = counted('Page', () => { const [note, setNote] = useState(''); return <><Header /><Note value={note} onChange={setNote} /><List rows={orders} Line={MemoRow as unknown as typeof Row} /></>; });
/** The state moved down to the only component that needs it. */
const OwnNote = counted('Note', () => { const [note, setNote] = useState(''); return <p><input id="note" value={note} onChange={e => setNote(e.target.value)} /> {note.length} letters</p>; });
export const Down = counted('Page', () => <><Header /><OwnNote /><List rows={orders} Line={Row} /></>);
/** The state in a wrapper that gets the rest as children. */
const Panel = counted('Panel', ({ children }: { children: ReactNode }) => { const [note, setNote] = useState(''); return <><Note value={note} onChange={setNote} />{children}</>; });
export const Children = counted('Page', () => <Panel><Header /><List rows={orders} Line={Row} /></Panel>);
