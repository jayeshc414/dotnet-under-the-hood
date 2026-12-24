// The version with the state at the top once more, written without any memo. run.js sends this file through the React Compiler.
import { useState } from 'react';
import type { Order } from './cascade';

export function HeaderView() { return <header><h1>Orders</h1></header>; }
export function RowView({ order }: { order: Order }) { return <tr><td>{order.id}</td><td>{order.customer}</td><td>{order.total.toFixed(2)}</td></tr>; }
export function ListView({ rows, Row }: { rows: Order[]; Row: typeof RowView }) { return <table><tbody>{rows.map(o => <Row key={o.id} order={o} />)}</tbody></table>; }
export function NoteView({ value, onChange }: { value: string; onChange: (v: string) => void }) { return <p><input id="note" value={value} onChange={e => onChange(e.target.value)} /> {value.length} letters</p>; }
export function PageView({ rows, Header, Note, List, Row }: { rows: Order[]; Header: typeof HeaderView; Note: typeof NoteView; List: typeof ListView; Row: typeof RowView }) {
  const [note, setNote] = useState('');
  return <><Header /><Note value={note} onChange={setNote} /><List rows={rows} Row={Row} /></>;
}
