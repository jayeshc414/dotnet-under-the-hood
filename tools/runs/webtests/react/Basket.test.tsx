// @vitest-environment jsdom
import { render, screen, cleanup } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, test, vi } from 'vitest';
import { Basket } from './Basket';

afterEach(cleanup);

test('shows the reduced price', async () => {
  const orders = { place: vi.fn().mockResolvedValue({ number: 1, total: 90 }) };
  render(<Basket orders={orders} />);

  await userEvent.click(screen.getByRole('button', { name: 'Order' }));

  expect((await screen.findByRole('status')).textContent).toBe('Thank you! 90.00 €');
  expect(orders.place).toHaveBeenCalledWith(100);
});

test('what one test costs', async () => {
  const times: number[] = [];
  for (let i = 0; i < 100; i++) {
    const start = performance.now();
    render(<Basket orders={{ place: async () => ({ number: 1, total: 90 }) }} />);
    await userEvent.click(screen.getByRole('button', { name: 'Order' }));
    await screen.findByRole('status');
    cleanup();
    times.push(performance.now() - start);
  }
  console.log(`one test: ${times.sort((a, b) => a - b)[50].toFixed(1)} ms`);
});
