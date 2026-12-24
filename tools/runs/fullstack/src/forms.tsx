// Pages for the jobs errors, complain, twice and jump of run.js.
import { useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { useForm, type FieldPath, type UseFormProps } from 'react-hook-form';

type Order = { email: string; quantity: number; address: { street: string; postCode: string } };
type Problem = { title?: string; status?: number; errors?: Record<string, string[]> };
const seen: string[] = [];
let start = performance.now();

/** "Address.PostCode" and "Lines[0].Quantity" from ASP.NET Core become "address.postCode" and "lines.0.quantity". */
export const toField = (key: string) => key.replace(/\[(\d+)\]/g, '.$1').split('.').map(p => p.charAt(0).toLowerCase() + p.slice(1)).join('.');

function OrderForm({ url, map }: { url: string; map: (key: string) => string }) {
  const { register, handleSubmit, setError, formState: { errors } } = useForm<Order>({ defaultValues: { email: 'ada', quantity: 0, address: { street: '', postCode: '12' } } });
  const send = handleSubmit(async order => {
    const response = await fetch(url, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(order) });
    if (response.ok) return;
    const problem: Problem = await response.json(); let first = true;
    for (const [key, messages] of Object.entries(problem.errors ?? {})) { setError(map(key) as FieldPath<Order>, { message: messages[0] }, { shouldFocus: first }); first = false; }
  });
  const show = (e?: { message?: string }) => e?.message && <p className="error">{e.message}</p>;
  return <form onSubmit={send} noValidate>
    <input id="email" {...register('email')} />{show(errors.email)}<input id="quantity" type="number" {...register('quantity', { valueAsNumber: true })} />{show(errors.quantity)}
    <input id="street" {...register('address.street')} />{show(errors.address?.street)}<input id="postCode" {...register('address.postCode')} />{show(errors.address?.postCode)}
    <button>Order</button></form>;
}

/** One field that checks while typing, when it is left, or at the first press of the button. */
function Email({ mode }: { mode: UseFormProps['mode'] }) {
  const { register, handleSubmit, formState: { errors } } = useForm<{ email: string }>({ mode, reValidateMode: 'onChange' });
  return <form onSubmit={handleSubmit(() => { })} noValidate><input id="email" {...register('email', { pattern: { value: /^[^@\s]+@[^@\s]+\.[a-z]{2,}$/i, message: 'not an email address' } })} />{errors.email && <p className="error">{errors.email.message}</p>}<input id="next" /></form>;
}

/** The button of a payment. `guard` switches it off while a request is on its way, `key` sends an idempotency key, `limit` gives up and tries again. */
function Pay({ guard, withKey, limit }: { guard?: boolean; withKey?: boolean; limit?: number }) {
  const [busy, setBusy] = useState(false); const key = useRef(crypto.randomUUID());
  const pay = async () => {
    setBusy(true);
    for (let attempt = 0; attempt < 2; attempt++) {
      try { await fetch('/api/pay', { method: 'POST', headers: withKey ? { 'idempotency-key': key.current } : {}, signal: limit && attempt === 0 ? AbortSignal.timeout(limit) : undefined }); break; } catch { /* no answer in time: once more */ }
    }
    setBusy(false);
  };
  return <button id="pay" disabled={guard && busy} onClick={pay}>Pay</button>;
}

/** Three quick presses on +. `naive` puts every answer on the page, `latest` only the last one. */
function Quantity({ latest }: { latest?: boolean }) {
  const [quantity, setQuantity] = useState(1); const last = useRef(0), wanted = useRef(1);
  const add = async () => {
    if (!last.current) start = performance.now();
    const mine = ++last.current, next = ++wanted.current; setQuantity(next);
    const answer = await (await fetch(`/api/quantity/${next}`, { method: 'PUT' })).json();
    if (!latest || mine === last.current) setQuantity(answer);
  };
  if (seen.at(-1)?.split(' ')[0] !== String(quantity)) seen.push(`${quantity} (${Math.round(performance.now() - start)})`);
  return <><output>{quantity}</output><button id="add" onClick={add}>+</button></>;
}

const pages: Record<string, () => React.JSX.Element> = {
  asTheyCome: () => <OrderForm url="/api/orders" map={k => k} />, mapped: () => <OrderForm url="/api/orders" map={toField} />,
  onChange: () => <Email mode="onChange" />, onBlur: () => <Email mode="onBlur" />, onTouched: () => <Email mode="onTouched" />, onSubmit: () => <Email mode="onSubmit" />,
  payPlain: () => <Pay />, payGuard: () => <Pay guard />, payRetry: () => <Pay guard limit={200} />, payKey: () => <Pay guard limit={200} withKey />,
  every: () => <Quantity />, latest: () => <Quantity latest />
};
Object.assign(window, { seen, show: (name: string) => { seen.length = 0; const Page = pages[name]; createRoot(document.getElementById('app')!).render(<Page />); } });
