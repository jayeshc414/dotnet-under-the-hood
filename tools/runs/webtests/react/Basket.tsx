import { useState } from 'react';

export type Orders = { place(amount: number): Promise<{ number: number; total: number }> };

export function Basket({ orders }: { orders: Orders }) {
  const [text, setText] = useState<string>();
  const order = async () => {
    try { setText(`Thank you! ${(await orders.place(100)).total.toFixed(2)} €`); } catch { setText('That didn’t work.'); }
  };
  return <><h1>Your basket</h1><button onClick={order}>Order</button>{text && <p role="status">{text}</p>}</>;
}
