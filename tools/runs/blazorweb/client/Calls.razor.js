export const heightOf = i => document.body.getBoundingClientRect().height + i;
export const heights = n => Array.from({ length: n }, (_, i) => heightOf(i));
