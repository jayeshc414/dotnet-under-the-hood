// Counts how often a component function runs. This file never goes through the React Compiler, so every call is counted.
import type { FunctionComponent } from 'react';

export const runs: Record<string, number> = {};
export function counted<P extends object>(name: string, Component: FunctionComponent<P>): FunctionComponent<P> {
  const Counted = (props: P) => { runs[name] = (runs[name] ?? 0) + 1; return Component(props); };
  Counted.displayName = name;
  return Counted;
}
export const reset = () => { for (const name of Object.keys(runs)) delete runs[name]; };
