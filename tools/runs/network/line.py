"""A line between two private networks on this computer, for Linux as root: python3 line.py --rtt 100 --mbit 10 --loss 1 [--seed 1] [--only down] -- command …

Everything between 10.77.0.1 (here, the network "uth-a") and 10.77.0.2 (the network "uth-b") goes through this program, packet by
packet. It delays them, sends at most so many megabits a second, and drops some. TCP, TLS and QUIC on top of it are the real ones.
The command runs in "uth-a"; what it starts with `ip netns exec uth-b …` runs on the other side. Prints how many packets were lost.
"""
import argparse, fcntl, heapq, os, random, selectors, struct, subprocess, sys, time

def sh(*a, **k): return subprocess.run(a, check=k.pop('check', True), **k)

def card(name, ns, address):
    """A virtual network card: whatever is sent to it can be read here, and the other way round."""
    fd = os.open('/dev/net/tun', os.O_RDWR | os.O_NONBLOCK)
    fcntl.ioctl(fd, 0x400454ca, struct.pack('16sH', name.encode(), 0x0001 | 0x1000))      # TUNSETIFF: IFF_TUN | IFF_NO_PI
    sh('ip', 'link', 'set', name, 'netns', ns)
    for c in (['addr', 'add', f'{address}/24', 'dev', name], ['link', 'set', name, 'mtu', '1400', 'up'], ['link', 'set', 'lo', 'up']): sh('ip', '-n', ns, *c)
    return fd

def main():
    p = argparse.ArgumentParser(); p.add_argument('--rtt', type=float, default=100); p.add_argument('--mbit', type=float, default=10); p.add_argument('--loss', type=float, default=0)
    p.add_argument('--seed', type=int, default=1); p.add_argument('--queue', type=float, default=100, help='ms of data that wait in front of a full line, more is dropped'); p.add_argument('command', nargs=argparse.REMAINDER)
    o = p.parse_args(); command = o.command[1:] if o.command[:1] == ['--'] else o.command
    dice, lost, sent = random.Random(o.seed), [0, 0], [0, 0]
    for ns in ('uth-a', 'uth-b'): sh('ip', 'netns', 'del', ns, check=False, stderr=subprocess.DEVNULL); sh('ip', 'netns', 'add', ns)
    try:
        cards = [card('utha0', 'uth-a', '10.77.0.1'), card('uthb0', 'uth-b', '10.77.0.2')]
        eyes = selectors.DefaultSelector()
        for i, fd in enumerate(cards): eyes.register(fd, selectors.EVENT_READ, i)
        work = subprocess.Popen(['ip', 'netns', 'exec', 'uth-a', *command])
        waiting, free, n = [], [0.0, 0.0], 0                                                 # free: when the line has sent everything so far
        while work.poll() is None:
            now = time.monotonic(); wait = 0.05 if not waiting else max(0, min(0.05, waiting[0][0] - now))
            for key, _ in eyes.select(wait):
                side = key.data
                for _ in range(64):
                    try: packet = os.read(cards[side], 2048)
                    except BlockingIOError: break
                    now = time.monotonic(); sent[side] += 1
                    start = max(free[side], now)
                    if dice.random() * 100 < o.loss or start - now > o.queue / 1000: lost[side] += 1; continue
                    free[side] = start + len(packet) * 8 / (o.mbit * 1e6); n += 1
                    heapq.heappush(waiting, (free[side] + o.rtt / 2000, n, 1 - side, packet))
            now = time.monotonic(); cut = os.path.exists('/tmp/uth-cut')                         # a file that cuts the cable, as long as it's there
            while waiting and waiting[0][0] <= now:
                _, _, to, packet = heapq.heappop(waiting)
                if cut: lost[1 - to] += 1; continue
                try: os.write(cards[to], packet)
                except OSError: pass
        print(f'line: {o.rtt:g} ms, {o.mbit:g} Mbit/s, {o.loss:g} % loss; {sent[0]} packets there ({lost[0]} lost), {sent[1]} back ({lost[1]} lost)', file=sys.stderr)
        sys.exit(work.returncode)
    finally:
        for ns in ('uth-a', 'uth-b'): sh('ip', 'netns', 'del', ns, check=False, stderr=subprocess.DEVNULL)

main()
