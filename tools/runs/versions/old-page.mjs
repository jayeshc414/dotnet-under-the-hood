// An old page of a customer, written for the first version of the API. It gets one answer per line and shows it.
import { createInterface } from 'node:readline';
for await (const line of createInterface({ input: process.stdin })) {
  try {
    const [p] = JSON.parse(line);
    console.log(`${p.id} ${p.name}: ${p.price.toFixed(2)} euros, ${{ InStock: 'in stock', SoldOut: 'sold out' }[p.status]}, ${p.updated.slice(11, 16)}, ${p.tags.length} tags`);
  } catch (e) { console.log(`!${e.name}: ${e.message}`); }
}
