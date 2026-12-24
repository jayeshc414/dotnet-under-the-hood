import { Component, Suspense, useState, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { Statistics } from '#pages'; // one.tsx or split.tsx, see run.js

declare const VERSION: string;
const icons = Object.values(import.meta.glob<string>('./icons/*.svg', { eager: true, query: '?url', import: 'default' }));

/** Shows what went wrong instead of an empty page. */
class Boundary extends Component<{ children: ReactNode }, { error?: Error }> {
  state: { error?: Error } = {};
  static getDerivedStateFromError(error: Error) { return { error }; }
  render() { return this.state.error ? <p id="error">{this.state.error.message}</p> : this.props.children; }
}

function App() {
  const [page, setPage] = useState('start');
  return (
    <>
      <h1 id="ready">Shop {VERSION}</h1>
      <button id="start" onClick={() => setPage('start')}>Start</button>
      <button id="statistics" onClick={() => setPage('statistics')}>Statistics</button>
      {page === 'start' ? <><p>Nothing to do today.</p>{icons.map(i => <img key={i} src={i} width={90} height={60} alt="" />)}</> : <Boundary><Suspense fallback={<p>Loading …</p>}><Statistics /></Suspense></Boundary>}
    </>
  );
}
// A file of an older version is gone: get the new page instead of showing an error.
if (location.search === '?wise') { addEventListener('vite:preloadError', e => { e.preventDefault(); location.reload(); }); }

createRoot(document.getElementById('root')!).render(<App />);
