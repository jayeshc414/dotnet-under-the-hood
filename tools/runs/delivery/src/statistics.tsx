import { useEffect, useRef } from 'react';
import { Chart, registerables } from 'chart.js';

declare const VERSION: string;
Chart.register(...registerables);

export default function Statistics() {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const chart = new Chart(canvas.current!, { type: 'bar', data: { labels: ['Mon', 'Tue', 'Wed'], datasets: [{ label: `Orders (${VERSION})`, data: [12, 19, 7] }] }, options: { animation: false } });
    return () => chart.destroy();
  }, []);
  return <canvas id="chart" ref={canvas} width={400} height={200} />;
}
