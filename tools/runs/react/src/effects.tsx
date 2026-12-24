// Pages for effects.js: loading data by hand and with a query cache, effects with and without a clean-up.
import { StrictMode, useEffect, useState, type ComponentType } from 'react';
import { createRoot } from 'react-dom/client';
import { QueryClient, QueryClientProvider, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

const get = async (url: string, signal?: AbortSignal) => { const r = await fetch(url, { signal }); if (!r.ok) throw new Error(String(r.status)); return r.json(); };
const log: [number, string][] = [];
const note = (text: string) => log.push([Math.round(performance.now()), text]);

// ---- a search: the answer for the first letter takes longer than the one for the second
function Results({ items, text }: { items: string[]; text: string }) { useEffect(() => { note(`shows ${items.join('+') || 'nothing'} for "${text}"`); }, [items, text]); return <ul id="results">{items.map(i => <li key={i}>{i}</li>)}</ul>; }
const search = (load: (text: string, set: (items: string[]) => void) => void | (() => void)) => () => {
  const [text, setText] = useState(''); const [items, setItems] = useState<string[]>([]);
  useEffect(() => { if (text) return load(text, setItems); }, [text]);
  return <><input id="q" value={text} onChange={e => setText(e.target.value)} /><Results items={items} text={text} /></>;
};
const Race = search((text, set) => { void get(`/search?q=${text}`).then(set); });
const Aborted = search((text, set) => { const c = new AbortController(); get(`/search?q=${text}`, c.signal).then(set, () => { }); return () => c.abort(); });
const Debounced = search((text, set) => { const c = new AbortController(); const t = setTimeout(() => void get(`/search?q=${text}`, c.signal).then(set, () => { }), 300); return () => { clearTimeout(t); c.abort(); }; });

// ---- a connection that opens in an effect
const connect = () => { note('connect'); (window as any).open_ = ((window as any).open_ ?? 0) + 1; return () => { note('disconnect'); (window as any).open_--; }; };
function Leaking() { useEffect(() => { connect(); }, []); return <p>live</p>; }
function Clean() { useEffect(() => connect(), []); return <p>live</p>; }
const visits = (Page: ComponentType) => () => { const [on, setOn] = useState(true); return <><button id="go" onClick={() => setOn(!on)}>go</button>{on && <Page />}</>; };

// ---- a timer that remembers an old value
function Stale() { const [n, setN] = useState(0); useEffect(() => { const t = setInterval(() => setN(n + 1), 50); return () => clearInterval(t); }, []); return <p id="n">{n}</p>; }
function Fresh() { const [n, setN] = useState(0); useEffect(() => { const t = setInterval(() => setN(c => c + 1), 50); return () => clearInterval(t); }, []); return <p id="n">{n}</p>; }

// ---- a total that is worked out in an effect, or while rendering
const totals: string[] = [];
function Effect() { const [q, setQ] = useState(1); const [total, setTotal] = useState(84); useEffect(() => { setTotal(q * 84); }, [q]); totals.push(`${q} x 84 = ${total}`); return <button id="add" onClick={() => setQ(q + 1)}>{total}</button>; }
function Plain() { const [q, setQ] = useState(1); const total = q * 84; totals.push(`${q} x 84 = ${total}`); return <button id="add" onClick={() => setQ(q + 1)}>{total}</button>; }

// ---- three levels, each loads its part when it appears, or all at once at the top
function useLoad(url: string) { const [data, setData] = useState<unknown>(); useEffect(() => { void get(url).then(setData); }, [url]); return data; }
function Lines() { const d = useLoad('/slow/lines'); return d ? <p id="done">lines</p> : null; }
function OrderPart() { const d = useLoad('/slow/order'); return d ? <Lines /> : null; }
function Waterfall() { const d = useLoad('/slow/customer'); return d ? <OrderPart /> : null; }
function Parallel() { const a = useLoad('/slow/customer'), b = useLoad('/slow/order'), c = useLoad('/slow/lines'); return a && b && c ? <p id="done">lines</p> : null; }

// ---- list and order, back and forth: how often does the user see a spinner?
const seen = (what: string) => { useEffect(() => { note(what); }, [what]); };
function ByHand({ url }: { url: string }) { const [data, setData] = useState<unknown>(); useEffect(() => { let live = true; setData(undefined); void get(url).then(d => { if (live) setData(d); }); return () => { live = false; }; }, [url]); seen(data ? `content ${url}` : `spinner ${url}`); return <p>{data ? 'content' : 'spinner'}</p>; }
const Cached = (staleTime: number) => ({ url }: { url: string }) => { const { data } = useQuery({ queryKey: [url], queryFn: () => get(url), staleTime }); seen(data ? `content ${url}` : `spinner ${url}`); return <p>{data ? 'content' : 'spinner'}</p>; };
const shop = (Part: ComponentType<{ url: string }>) => () => { const [url, setUrl] = useState('/slow/orders'); return <><button id="list" onClick={() => setUrl('/slow/orders')}>orders</button><button id="order" onClick={() => setUrl('/slow/orders/7')}>order 7</button><Part key={url} url={url} /></>; };

// ---- three parts of the page want the same customer
function Name() { const d = useLoad('/slow/customer'); return <span>{d ? 'Ada' : '…'}</span>; }
function QueryName() { const { data } = useQuery({ queryKey: ['customer'], queryFn: () => get('/slow/customer') }); return <span>{data ? 'Ada' : '…'}</span>; }
const three = (Part: ComponentType) => () => <><Part /><Part /><Part /></>;

// ---- a change on the server, and what is loaded again
function After() {
  const client = useQueryClient();
  const orders = useQuery({ queryKey: ['orders'], queryFn: () => get('/slow/orders'), staleTime: 60_000 }), count = useQuery({ queryKey: ['orders', 'count'], queryFn: () => get('/slow/orders/count'), staleTime: 60_000 }), customer = useQuery({ queryKey: ['customer'], queryFn: () => get('/slow/customer'), staleTime: 60_000 });
  const cancel = useMutation({ mutationFn: () => fetch('/slow/orders/7', { method: 'DELETE' }), onSuccess: () => client.invalidateQueries({ queryKey: ['orders'] }) });
  return <button id="cancel" onClick={() => cancel.mutate()}>{orders.data && count.data && customer.data ? 'ready' : '…'}</button>;
}
function Failing() { const { isError, failureCount } = useQuery({ queryKey: ['missing'], queryFn: () => get('/missing') }); seen(isError ? `error after ${failureCount} tries` : 'spinner'); return <p id={isError ? 'error' : 'wait'}>x</p>; }

const pages: Record<string, ComponentType> = {
  race: Race, aborted: Aborted, debounced: Debounced, leaking: visits(Leaking), clean: visits(Clean), stale: Stale, fresh: Fresh, effect: Effect, plain: Plain,
  waterfall: Waterfall, parallel: Parallel, byHand: shop(ByHand), cached: shop(Cached(0)), cachedMinute: shop(Cached(60_000)), threeByHand: three(Name), threeQueries: three(QueryName), after: After, failing: Failing
};
Object.assign(window, { log, totals, show: (name: string, strict = false) => {
  const Page = pages[name], client = new QueryClient(), page = <QueryClientProvider client={client}><Page /></QueryClientProvider>;
  log.length = 0; createRoot(document.getElementById('app')!).render(strict ? <StrictMode>{page}</StrictMode> : page);
} });
