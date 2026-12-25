"""Starts the programs of this folder and attaches the .NET tools to them: python3 run.py patients flame dump …
Build first: dotnet publish -c Release -o publish, and for `flame`, `clocks` (as root, Linux 6.4 or newer) and `dump` also the reader: see reader/reader.csproj. The tools (dotnet-counters, dotnet-trace, dotnet-gcdump, dotnet-dump, dotnet-stack)
come from `dotnet tool install -g …`; UTH_TOOLS names another folder for them."""
import csv, json, os, re, shutil, subprocess, sys, tempfile, threading, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__)); APP = os.path.join(HERE, 'publish', 'perf'); TMP = tempfile.mkdtemp(prefix='uth-perf-')
PLACES = [p for p in (os.environ.get('UTH_TOOLS', ''), os.path.expanduser('~/.dotnet/tools')) if p]; OPEN = urllib.request.build_opener(urllib.request.ProxyHandler({}))
def tool(name): return next((os.path.join(p, name) for p in PLACES if os.path.exists(os.path.join(p, name))), name)
def run(*a, **k): r = subprocess.run([str(x) for x in a], capture_output=True, text=True, **k); return r.stdout + r.stderr
def say(*a): print(*a, flush=True)
def mb(path): return f'{os.path.getsize(path) / 1e6:.1f} MB' if os.path.exists(path) else 'no file'

class App:
    """A program of ours, until the end of the with block."""
    def __init__(self, *args, env=None, port=5600): self.args, self.env, self.port, self.log = args, dict(os.environ, **(env or {})), port, os.path.join(TMP, f'watch{time.time_ns()}')
    def __enter__(self):
        extra = ['--port', str(self.port), '--watch', self.log] if self.args[0] == 'serve' else []
        self.p = subprocess.Popen([APP, *map(str, self.args), *extra], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, env=self.env); self.pid = int(self.p.stdout.readline().split()[1]); return self
    def __exit__(self, *_): self.p.kill(); self.p.wait()
    def url(self, path): return f'http://localhost:{self.port}{path}'
    def get(self, path): return OPEN.open(self.url(path), timeout=60).read().decode()
    def load(self, kind, path, n, seconds, *more): return subprocess.Popen([APP, 'load', kind, self.url(path), str(n), str(seconds), *more], stdout=subprocess.PIPE, text=True)
    def seconds(self): return [dict(zip(['s'] + w[1::2], map(float, [w[0]] + w[2::2]))) for w in map(str.split, open(self.log))]
def answer(p): return p.communicate()[0].strip()

def counters(pid, seconds):
    """The built-in metrics over some seconds, by dotnet-counters. In a file, thread count and queue length are changes per second: the app's own log has the totals."""
    out = os.path.join(TMP, f'c{pid}.csv'); run(tool('dotnet-counters'), 'collect', '-p', pid, '--format', 'csv', '-o', out, '--duration', f'00:00:{seconds:02d}', '--counters', 'System.Runtime')
    rows = {}
    for r in csv.DictReader(open(out)): rows.setdefault(re.sub(r' \(.*', '', r['Counter Name']) + ('|' + re.search(r'\[(.*?)\]', r['Counter Name']).group(1) if '[' in r['Counter Name'] else ''), []).append(float(r['Mean/Increment']))
    return rows

def patients():
    """Six services with the same load, and what the counters say about each of them."""
    with App('serve', port=5700):
        for path, callers in (('/healthy', 50), ('/cpu', 50), ('/garbage', 50), ('/leak', 50), ('/blocked', 200), ('/awaited', 200), ('/connection', 50), ('/quantities/parse', 50), ('/quantities/try', 50)):
            with App('serve') as a:
                load = a.load('closed', path, callers, 10); time.sleep(2.5); c = counters(a.pid, 6); text = answer(load); log = [s for s in a.seconds() if 3 <= s['s'] <= 9]
                def get(name, how): v = [x for k, x in c.items() if k.startswith(name)]; v = [sum(t) for t in zip(*v)] if v else [0]; return how(v)
                avg = lambda v: sum(v) / len(v); say(f"{path:11} {text}")
                say('            ' + '; '.join([f"cpu {get('dotnet.process.cpu.time', avg) * 100 / os.cpu_count():.0f} %", f"allocated {get('dotnet.gc.heap.total_allocated', avg) / 1e6:.0f} MB/s", f"GC pause {get('dotnet.gc.pause.time', avg) * 100:.1f} %", f"gen 2 {get('dotnet.gc.collections|gc.heap.generation=gen2', sum):.0f}",
                    f"heap {get('dotnet.gc.last_collection.heap.size', lambda v: v[0]) / 1e6:.0f} -> {get('dotnet.gc.last_collection.heap.size', lambda v: v[-1]) / 1e6:.0f} MB", f"threads {log[0]['threads']:.0f} -> {log[-1]['threads']:.0f}", f"queue {max(s['queue'] for s in log):.0f}", f"lock waits {get('dotnet.monitor.lock_contentions', avg):.0f}/s", f"exceptions {get('dotnet.exceptions', avg):.0f}/s", f"the server says p50 {log[-1]['server-p50']:.0f} ms, p99 {log[-1]['server-p99']:.0f} ms"]))

def starve():
    """200 callers against .Result, second by second; then with more threads from the start; then with await."""
    with App('serve', port=5700):
        for title, path, extra in (('.Result', '/blocked', []), ('.Result, 200 threads from the start', '/blocked', ['--threads', '200']), ('await', '/awaited', [])):
            with App('serve', *extra) as a:
                text = answer(a.load('closed', path, 200, 25 if title == '.Result' else 8, 'seconds')); say(title + ': ' + text.split('\n')[0])
                for s in a.seconds(): say(f"   {s['s']:2.0f} s  threads {s['threads']:.0f}, queue {s['queue']:.0f}, answered {s['answered']:.0f}, the server says {s['server-p50']:.0f} ms")

def starve_more():
    """200 threads from the start are enough for 200 callers. And for 260 or 400? Counts what's answered in 15 seconds."""
    with App('serve', port=5700):
        for callers in (200, 260, 400):
            for title, path, extra in (('.Result, 200 threads', '/blocked', ['--threads', '200']), ('await', '/awaited', [])):
                with App('serve', *extra) as a: load = a.load('closed', path, callers, 15, 'seconds'); time.sleep(17); load.kill(); v = a.seconds(); say(f"{callers} callers, {title}: {sum(s['answered'] for s in v):.0f} answers in 15 s, {max(s['threads'] for s in v):.0f} threads, by second:", ' '.join(f"{s['answered']:.0f}" for s in v))

def samples(trace, top='PerfLab'):
    """Time per stack of our own methods, from a trace in the Speedscope format: {('Handle', 'Check'): ms}. A stack begins at the first method of ours."""
    data = json.load(open(trace)); names = [re.sub(r'\(.*', '', f['name']).split('!')[-1] for f in data['shared']['frames']]; total = {}
    for p in data['profiles']:
        stack, last = [], None
        for e in p['events']:
            if stack and last is not None and e['at'] > last:
                own = [names[i] for i in stack]; at = next((i for i, n in enumerate(own) if n.startswith(top)), None)
                if at is not None: total[tuple(own[at:])] = total.get(tuple(own[at:]), 0) + e['at'] - last
            last = e['at']
            if e['type'] == 'O': stack.append(e['frame'])
            else: stack.pop()
    return total
def reader(*args): return run('dotnet', os.path.join(HERE, 'reader', 'bin', 'Debug', 'net10.0', 'reader.dll'), *args)
def folded(trace, top):
    """The same from a trace of collect-linux, whose samples come from the processor. One sample a millisecond and processor."""
    total = {}
    for l in reader('cpu', trace).split('\n'):
        n, *own = l.split(';'); at = next((i for i, f in enumerate(own) if f.startswith(top)), None)
        if at is not None: total[tuple(own[at:])] = total.get(tuple(own[at:]), 0) + int(n)
    return total
def leaves(stacks, n=8):
    """Where the samples end: the innermost method, without the words that dotnet-trace adds."""
    whole, own = sum(stacks.values()) or 1, {}
    for s, ms in stacks.items(): s = [f for f in s if f not in ('CPU_TIME', 'UNMANAGED_CODE_TIME')]; own[s[-1]] = own.get(s[-1], 0) + ms
    for name, ms in sorted(own.items(), key=lambda x: -x[1])[:n]: say(f'    {ms / whole * 100:5.1f} %  ends in {name}')
def tree(stacks, least=.015):
    """Prints the stacks as a tree: the share of the time in a method with everything it calls, and in the method itself."""
    whole = sum(stacks.values()) or 1
    def show(prefix, depth):
        inside = {}
        for s, ms in stacks.items():
            if s[:len(prefix)] == prefix and len(s) > len(prefix): inside[s[len(prefix)]] = inside.get(s[len(prefix)], 0) + ms
        for name, ms in sorted(inside.items(), key=lambda x: -x[1]):
            if ms / whole >= least:
                own = stacks.get(prefix + (name,), 0); say(f"  {'  ' * depth}{ms / whole * 100:5.1f} %  {name}{f'  (itself {own / whole * 100:.1f} %)' if own / whole >= least else ''}")
                if depth < 9: show(prefix + (name,), depth + 1)
    show((), 0)
def trace(pid, seconds, profile='dotnet-sampled-thread-time', kind='collect'):
    out = os.path.join(TMP, f't{time.time_ns()}.nettrace'); log = run(tool('dotnet-trace'), kind, '-p', pid, '--profile', profile, '--duration', f'00:00:00:{seconds:02d}', '-o', out)
    if not os.path.exists(out): say(log[-600:]); return None, None
    run(tool('dotnet-trace'), 'convert', out, '--format', 'Speedscope'); return out, out.replace('.nettrace', '.speedscope.json')

def flame():
    """Where does an order spend its time? Before and after one line is changed, with both samplers, reduced to our methods and what they call first."""
    for title, path in (('new Regex for every line', '/order'), ('one Regex for all', '/order?fixed=1')):
        with App('serve') as a: a.load('closed', path, 4, 2).wait(); say(f"{title}: {answer(a.load('closed', path, 4, 5))}")
        for kind, profile in (('collect', 'dotnet-sampled-thread-time'), ('collect-linux', 'cpu-sampling')):
            with App('serve') as a:
                load = a.load('closed', path, 4, 11); time.sleep(3); raw, speed = trace(a.pid, 5, profile, kind); load.kill(); st = samples(speed, 'PerfLab.Order') if kind == 'collect' else folded(raw, 'PerfLab.Order'); short = {}
                for s, ms in st.items():
                    ours = [f for f in s if f.startswith('PerfLab.Order')]; rest = [f for f in s if f not in ours and f not in ('CPU_TIME', 'UNMANAGED_CODE_TIME')]; key = tuple(['PerfLab.Order.Handle'] + [f for f in ours if f != 'PerfLab.Order.Handle'] + rest[:1]); short[key] = short.get(key, 0) + ms
                say(f' {kind}: {mb(raw)}'); tree(short, .008)
def clocks():
    """The same service seen by two samplers: every thread 100 times a second at the next safe point, or whatever is on a processor right now."""
    with App('serve', port=5700):
        for path, top, callers in (('/order', 'PerfLab.Order', 4), ('/blocked', 'Microsoft.AspNetCore.Routing.EndpointMiddleware', 40)):
            for kind, profile in (('collect', 'dotnet-sampled-thread-time'), ('collect-linux', 'cpu-sampling')):
                with App('serve') as a:
                    load = a.load('closed', path, callers, 12); time.sleep(3); raw, speed = trace(a.pid, 5, profile, kind); load.kill(); st = samples(speed, top) if kind == 'collect' else folded(raw, top)
                    say(f'{path} with {kind} {profile}: {sum(st.values()) / 5000:.2f} threads in {top}'); leaves(st); tree(st, .04)

def heap(pid, name):
    out = os.path.join(TMP, name + '.gcdump'); w = time.time(); log = run(tool('dotnet-gcdump'), 'collect', '-p', pid, '-o', out); say(f'gcdump {name}: {mb(out)} after {time.time() - w:.1f} s {"" if os.path.exists(out) else log[-300:]}'); return out
def types(dump):
    found = {}
    for l in run(tool('dotnet-gcdump'), 'report', dump).split('\n'):
        m = re.match(r'\s*([\d.,]+)\s+([\d.,]+)\s+(\S.*)', l)
        if m and not l.strip().startswith('Object'): name = re.sub(r'\s+\[.*|\s+\(.*', '', m[3]).strip(); a, b = (int(re.sub(r'\D', '', x)) for x in (m[1], m[2])); s = found.get(name, (0, 0)); found[name] = (s[0] + a * b, s[1] + b)   # the report gives the size of one object
    return found
def analyze(dump, *commands): return run(tool('dotnet-dump'), 'analyze', dump, *[x for c in commands + ('exit',) for x in ('-c', c)])
def dump():
    """Two pictures of the heap, 2,000 visits apart, and then who holds the pages."""
    with App('serve') as a:
        for _ in range(200): a.get('/healthy'); a.get('/page')
        first = heap(a.pid, 'first')
        for _ in range(2000): a.get('/healthy'); a.get('/page')
        second = heap(a.pid, 'second'); one, two = types(first), types(second)
        for name in sorted(two, key=lambda n: one.get(n, (0, 0))[0] - two[n][0])[:7]: say(f'  {name}: {one.get(name, (0, 0))[1]} -> {two[name][1]} objects, {one.get(name, (0, 0))[0] / 1e6:.1f} -> {two[name][0] / 1e6:.1f} MB')
        say(reader('roots', second, 'ProductPage')); full = os.path.join(TMP, 'shop.dmp'); w = time.time(); run(tool('dotnet-dump'), 'collect', '-p', a.pid, '--type', 'Heap', '-o', full); say(f'dump: {mb(full)} after {time.time() - w:.1f} s')
        listing = analyze(full, 'dumpheap -stat -type ProductPage', 'dumpheap -short -type ProductPage'); say(re.sub(r'(?m)^[0-9a-f]{12,16}\s*$\n?', '', listing)[-900:]); address = re.findall(r'^([0-9a-f]{12,16})\s*$', listing, re.M)
        if address: say(analyze(full, f'gcroot {address[len(address) // 2]}')[-1600:])
def growth():
    """What stays on the heap after more and more visits: a normal page, one with a cache of 500 pictures, one that is never forgotten."""
    for title, path in (('normal', '/healthy'), ('cache', '/cached/{}'), ('leak', '/page')):
        with App('serve') as a:
            row = []
            for i in range(2001):
                if i % 400 == 0: row.append(f"{i} visits: {json.loads(a.get('/collect'))['heap'] / 1e6:.1f} MB")
                a.get(path.format(i))
            say(f'{title}: ' + ', '.join(row))
def port():
    """Who gets in through the diagnostic port? Another user, a process that has it switched off, and "containers" made of namespaces (needs root)."""
    def ask(*a): out = run(*a); return 'works' if 'File saved' in out else next((l.strip()[:190] for l in reversed(out.split('\n')) if 'Exception:' in l or 'No supported' in l), out[-200:])
    counters = ('dotnet-counters', 'collect', '--duration', '00:00:02', '-o', '/tmp/uth-port.csv'); home = os.path.join(TMP, 'tools'); shutil.copytree(os.path.realpath(PLACES[0]), home, symlinks=True); os.chmod(TMP, 0o755); T = lambda place, *a: (f'{place}/{a[0]}', *a[1:])
    with App('serve') as a:
        say('the door:', run('sh', '-c', f'ls -la /tmp/dotnet-diagnostic-{a.pid}-*').strip()); say('the same user:', ask(*T(home, *counters), '-p', a.pid))
        run('rm', '-f', '/tmp/uth-port.csv'); say('another user:', ask('setpriv', '--reuid=65534', '--regid=65534', '--clear-groups', 'env', f'HOME={TMP}', *T(home, *counters), '-p', a.pid))
    with App('serve', env={'DOTNET_EnableDiagnostics': '0'}) as a: say('switched off:', run('sh', '-c', f'ls /tmp/dotnet-diagnostic-{a.pid}-*').strip()[:60], '|', ask(*T(home, *counters), '-p', a.pid))
    box = subprocess.Popen(['unshare', '--mount', '--pid', '--fork', '--mount-proc', 'bash', '-c', f'mount --make-rprivate /; mount --bind {home} /mnt; mount -t tmpfs none /tmp; cd /; exec {APP} serve --port 5652'], stdout=subprocess.DEVNULL); time.sleep(2)
    pid = run('pgrep', '-P', box.pid).strip(); enter = ('nsenter', '-t', pid); say(f'in a box of its own: {pid} outside,', run('sh', '-c', f'grep NSpid /proc/{pid}/status').split()[-1], 'inside'); inner = T('/mnt', *counters)
    say('  from the host, as root:', ask(*T(home, *counters), '-p', pid))
    say('  from a sidecar that sees the processes, with its own /tmp:', ask(*enter, '-p', '--', 'unshare', '--mount', 'bash', '-c', f"mount --make-rprivate /; mount --bind {home} /mnt; mount -t tmpfs none /tmp; mount -t proc proc /proc; cd /; {' '.join(inner)} -p 1"))
    say('  the same, but through /proc/1/root/tmp, with --diagnostic-port:', ask(*enter, '-p', '--', 'unshare', '--mount', 'bash', '-c', f"mount --make-rprivate /; mount --bind {home} /mnt; mount -t tmpfs none /tmp; mount -t proc proc /proc; cd /; {' '.join(inner)} --diagnostic-port $(ls /proc/1/root/tmp/dotnet-diagnostic-1-*),connect"))
    say('  with the same /tmp, its own processes, and --diagnostic-port:', ask(*enter, '-m', '--', 'unshare', '--pid', '--fork', '--mount-proc', 'bash', '-c', f"cd /; {' '.join(inner)} --diagnostic-port $(ls /tmp/dotnet-diagnostic-1-*),connect"))
    say('  with both:', ask(*enter, '-p', '-m', '--', 'bash', '-c', f"cd /; {' '.join(inner)} -p 1"))
    run(f'{home}/dotnet-dump', 'collect', '-p', pid, '--type', 'Mini', '-o', '/tmp/uth-inner.dmp'); say('  a dump taken from the host lies on the host:', os.path.exists('/tmp/uth-inner.dmp'), '| in the box:', run(*enter, '-m', 'ls', '/tmp/uth-inner.dmp').strip())
    run('kill', pid); box.wait()
def monitor():
    """dotnet-monitor collects by itself: a picture of the heap when it gets too big. And what happens to an app that waits for it?"""
    folder = os.path.join(TMP, 'found'); os.makedirs(folder); sock, settings = os.path.join(TMP, 'port.sock'), os.path.join(TMP, 'settings.json')
    rule = lambda trigger, values, action: {'Filters': [{'Key': 'ProcessName', 'Value': 'perf'}], 'Trigger': {'Type': trigger, 'Settings': values}, 'Actions': [{'Type': action, 'Settings': {'Egress': 'folder'}}], 'Limits': {'ActionCount': 1}}
    json.dump({'DiagnosticPort': {'ConnectionMode': 'Listen', 'EndpointName': sock}, 'Egress': {'FileSystem': {'folder': {'directoryPath': folder}}}, 'CollectionRules': {
        'HeapTooBig': rule('EventCounter', {'ProviderName': 'System.Runtime', 'CounterName': 'gc-heap-size', 'GreaterThan': 60, 'SlidingWindowDuration': '00:00:05'}, 'CollectGCDump')}}, open(settings, 'w'))
    for title, value in (('nobody there, suspend (the default)', sock), ('nobody there, nosuspend', sock + ',nosuspend')):
        app = subprocess.Popen([APP, 'serve', '--port', '5653'], env=dict(os.environ, DOTNET_DiagnosticPorts=value), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); time.sleep(4)
        try: OPEN.open('http://127.0.0.1:5653/healthy', timeout=2).read(); say(title + ': the app answers')
        except Exception as e: say(title + ': no answer after 4 s:', type(e).__name__)
        app.kill(); app.wait()
    log = open(os.path.join(TMP, 'monitor.log'), 'w'); watcher = subprocess.Popen([tool('dotnet-monitor'), 'collect', '--no-auth', '--urls', 'http://127.0.0.1:5660', '--metrics', 'false', '--configuration-file-path', settings], stdout=log, stderr=log)
    while not os.path.exists(sock): time.sleep(0.2)
    with App('serve', env={'DOTNET_DiagnosticPorts': sock}) as a:
        start = time.time(); seen = set(); tell = lambda what: say(f'  {time.time() - start:5.1f} s: {what}'); time.sleep(3); tell('2,000 visits begin')
        for _ in range(2000): a.get('/page')
        tell(f"done, the heap has {json.loads(a.get('/collect'))['heap'] / 1e6:.0f} MB")
        while time.time() - start < 45 and not seen:
            for f in sorted(set(os.listdir(folder)) - seen): seen.add(f); time.sleep(0.5); tell(f'a new file: {f}, {mb(os.path.join(folder, f))}')
            for _ in range(30): a.get('/healthy'); time.sleep(0.01)      # some normal traffic
    watcher.terminate(); watcher.wait(); say(open(log.name).read()[-600:] if not seen else '')
def native():
    """Memory that the collector knows nothing about."""
    with App('serve') as a:
        for mbs in (0, 200, 200, 200):
            if mbs: a.get(f'/native/{mbs}')
            say(f'  +{mbs} MB of native memory: {a.get("/collect")}')

def locks():
    """Two threads that hold what the other one wants."""
    with App('locks') as a:
        time.sleep(1); say(run(tool('dotnet-stack'), 'report', '-p', a.pid)[-2600:]); full = os.path.join(TMP, 'locks.dmp'); run(tool('dotnet-dump'), 'collect', '-p', a.pid, '-o', full); say(analyze(full, 'syncblk', 'clrthreads')[-2600:])
def new_lock():
    """The same with System.Threading.Lock: what does the dump know about it?"""
    with App('newlocks') as a:
        time.sleep(1); s = run(tool('dotnet-stack'), 'report', '-p', a.pid); say('\n'.join(l for l in s.split('\n') if 'Lock' in l or 'Order' in l)); full = os.path.join(TMP, 'newlock.dmp'); run(tool('dotnet-dump'), 'collect', '-p', a.pid, '-o', full)
        say(analyze(full, 'syncblk')[-700:]); found = analyze(full, 'dumpheap -type System.Threading.Lock -short'); at = [l.strip() for l in found.split('\n') if re.fullmatch('[0-9a-f]{10,16}', l.strip())]; say(len(at), 'locks'); say('\n'.join(l for o in at for l in analyze(full, f'dumpobj {o}').split('\n') if '_owningThreadId' in l or '_state' in l or 'Name:' in l))
        say(analyze(full, 'clrthreads')[-1300:])
def forgotten():
    """200 orders that wait for something no thread is doing."""
    with App('forgotten') as a:
        time.sleep(1.5); s = run(tool('dotnet-stack'), 'report', '-p', a.pid); say('lines of our code in the stacks:', len(re.findall('ReserveStock|HandleOrder|WaitForWarehouse', s)), 'of', len(s.split('\n'))); full = os.path.join(TMP, 'forgotten.dmp'); run(tool('dotnet-dump'), 'collect', '-p', a.pid, '-o', full)
        say(analyze(full, 'dumpasync --stats', 'dumpasync --coalesce')[-2600:])
def standing():
    """Where do the threads stand while the pool is starving? Equal stacks are counted."""
    with App('serve', port=5700):
        with App('serve') as a:
            load = a.load('closed', '/blocked', 200, 14); time.sleep(8); text = run(tool('dotnet-stack'), 'report', '-p', a.pid); load.kill(); stacks = {}
            for t in re.split(r'\n(?=Thread \()', text): key = '\n'.join(re.sub(r'\(.*', '', l.strip()) for l in t.split('\n')[1:] if l.strip()); stacks[key] = stacks.get(key, 0) + 1
            for key, n in sorted(stacks.items(), key=lambda x: -x[1])[:4]: say(f'{n} threads:\n    ' + '\n    '.join(key.split('\n')[:22]))
def convoy():
    """One lock for everybody: how much of the machine is used?"""
    for path, callers in (('/lock', 1), ('/lock', 4), ('/lock', 50), ('/lock/short', 1), ('/lock/short', 4), ('/lock/short', 50), ('/lock/none', 50)):
        with App('serve') as a: load = a.load('closed', path, callers, 6); time.sleep(1.5); c = counters(a.pid, 4); cpu = sum(sum(v) / len(v) for k, v in c.items() if k.startswith('dotnet.process.cpu.time')); w = c.get('dotnet.monitor.lock_contentions', [0]); say(f'{path} {answer(load)}; cpu {cpu * 25:.0f} %, {sum(w) / len(w):.0f} lock waits a second')

def modes():
    """The same service with the garbage collector in four ways."""
    for title, env in (('workstation', {'DOTNET_gcServer': '0'}), ('server, adapts (default)', {'DOTNET_gcServer': '1'}), ('server, without adaptation', {'DOTNET_gcServer': '1', 'DOTNET_GCDynamicAdaptationMode': '0'}), ('server, ConserveMemory 7', {'DOTNET_gcServer': '1', 'DOTNET_GCConserveMemory': '7'})):
        with App('serve', env=env) as a:
            load = a.load('closed', '/garbage', 50, 9); time.sleep(2.5); c = counters(a.pid, 5); text = answer(load); pause = c.get('dotnet.gc.pause.time', [0]); w = max(s['working'] for s in a.seconds()); say(f'{title}: {text}; GC pause {sum(pause) / len(pause) * 100:.1f} %, working set up to {w:.0f} MB')
def export():
    """2,000 orders as CSV, in four ways."""
    for version in ('plus', 'builder', 'lines', 'direct'):
        with App('serve') as a:
            a.load('closed', '/export/' + version, 8, 2).wait(); load = a.load('closed', '/export/' + version, 8, 7); time.sleep(1); c = counters(a.pid, 5); text = answer(load); get = lambda n: sum(sum(v) / len(v) for k, v in c.items() if k.startswith(n)); rate = float(re.search(r'([\d.]+) answers', text)[1])
            say(f"{version:8} {text}; {get('dotnet.gc.heap.total_allocated') / 1e6:.0f} MB/s, {get('dotnet.gc.heap.total_allocated') / rate / 1000:.1f} KB per answer, GC pause {get('dotnet.gc.pause.time') * 100:.1f} %, {len(a.get('/export/' + version)) / 1000:.0f} KB of text")
def garbage():
    """Which types and which methods make the garbage? By sampling the allocations."""
    with App('serve') as a:
        load = a.load('closed', '/export/plus', 4, 9); time.sleep(2); out = os.path.join(TMP, 'alloc.nettrace'); run(tool('dotnet-trace'), 'collect', '-p', a.pid, '--profile', 'gc-verbose', '--duration', '00:00:00:04', '-o', out); load.kill(); say(mb(out)); say(run(tool('dotnet-trace'), 'report', out, 'topN', '--inclusive', '-n', 12)[:1800])

def polite():
    """A server that stops for two seconds, asked by ten callers who wait politely, and by 250 requests a second that don't."""
    for kind, n in (('closed', 10), ('open', 250)):
        with App('serve') as a:
            load = a.load(kind, '/quick', n if kind == 'open' else n, 10, 'seconds'); time.sleep(4); a.get('/pause/2000'); say(answer(load))
def knee():
    """More and more requests a second for a service whose work takes 4 ms of processor time."""
    with App('serve') as a: a.load('closed', '/work/4000', 8, 3).wait(); say('as much as it can: ' + answer(a.load('closed', '/work/4000', 16, 5)))
    for rate in (100, 300, 500, 600, 700, 800, 900, 1000, 1200):
        with App('serve') as a: a.load('open', '/work/4000', 200, 2).wait(); say(answer(a.load('open', '/work/4000', rate, 8)))
def checkout():
    """Where do the milliseconds of an order go, and what does each change bring?"""
    with App('serve', port=5700), App('serve') as a:
        for title, query in (('as it is', ''), ('the sum twice as fast', '?faster=1'), ('the mail later', '?later=1'), ('the prices together', '?together=1'), ('prices together, mail later', '?together=1&later=1')):
            all_ = [json.loads(a.get('/checkout' + query)) for _ in range(40)][10:]; mid = lambda v: sorted(v)[len(v) // 2]; say(f"{title}: {mid([x['total'] for x in all_]):.0f} ms, processor {mid([x['cpu'] for x in all_]):.1f} ms; " + ', '.join(f"{s['name']} {mid([x['steps'][i]['from'] for x in all_]):.0f}+{mid([x['steps'][i]['ms'] for x in all_]):.0f}" for i, s in enumerate(all_[0]['steps'])))
def own():
    """Fifty callers, ten connections: what the shop's own numbers say."""
    with App('serve') as a:
        load = a.load('closed', '/connection', 50, 9); time.sleep(2); out = os.path.join(TMP, 'own.csv'); run(tool('dotnet-counters'), 'collect', '-p', a.pid, '--format', 'csv', '-o', out, '--duration', '00:00:05', '--counters', 'Shop'); say(answer(load)); say('\n'.join(l for l in open(out).read().split('\n')[-8:]))
def cold():
    """The first requests after a start, one after the other, and then 200 a second from the first moment on."""
    global APP; usual, ready = APP, os.path.join(HERE, 'publish', 'ready', 'perf')   # dotnet publish -c Release -o publish/ready -p:PublishReadyToRun=true -r linux-x64 --self-contained false
    with App('serve', port=5700) as other:
        for title, env in (('as it is', {}), ('everything compiled at once', {'DOTNET_TieredCompilation': '0'}), ('compiled before (ReadyToRun)', {})):
            firsts = []; APP = ready if 'before' in title and os.path.exists(ready) else usual
            for _ in range(5):
                with App('serve', env=env) as a:
                    times = []
                    for _ in range(300): w = time.time(); a.get('/order'); times.append((time.time() - w) * 1000)
                    firsts.append([times[0], times[1], times[2], times[9], times[99], sorted(times[-50:])[25]])
            say(f'{title}: request 1, 2, 3, 10, 100 and later: ' + ', '.join(f'{sorted(x)[2]:.1f}' for x in zip(*firsts)) + ' ms')
            with App('serve', env=env) as a: say('  ' + answer(a.load('open', '/order', 200, 4, 'seconds', 'warm=' + other.url('/order'))).replace('\n', '\n  ')); APP = usual
def warm_first():
    """Two new servers, 200 customers a second from the first moment on. One of them asked itself 50 times before it said that it's ready."""
    with App('serve', port=5700) as other:
        for title, before in (('straight away', 0), ('asked itself 50 times before', 50)):
            for _ in range(3):
                with App('serve') as a:
                    w = time.time(); [a.get('/order') for _ in range(before)]; took = time.time() - w; say(f"{title} ({took * 1000:.0f} ms):", answer(a.load('open', '/order', 200, 4, 'warm=' + other.url('/order'))).split('\n')[0])
def warm():
    """The first seconds after the start."""
    for title, env in (('as it is', {}), ('without tiered compilation', {'DOTNET_TieredCompilation': '0'})):
        with App('serve', env=env) as a: say(title + ': ' + answer(a.load('open', '/order?fixed=1', 400, 8, 'seconds')))

def cost():
    """What a tool costs while it's looking: 500 requests a second, and ten million small objects on the heap."""
    def one(title, action):
        with App('serve') as a:
            a.get('/fill/5'); a.get('/collect'); a.load('open', '/healthy', 500, 2).wait()
            load = a.load('open', '/healthy', 500, 11); time.sleep(3); w = time.time(); note = action(a.pid) if action else ''; took = time.time() - w; say(f'{title}: {answer(load)}{f"; the tool took {took:.1f} s" if action else ""} {note or ""}; heap {a.seconds()[-1]["heap"]:.0f} MB')
    out = lambda n: os.path.join(TMP, n)
    one('no tool', None); one('counters', lambda p: counters(p, 6) and '')
    for profile in ('dotnet-sampled-thread-time', 'gc-verbose', 'gc-collect'): one('trace ' + profile, lambda p: mb(trace(p, 5, profile)[0]))
    one('stack', lambda p: run(tool('dotnet-stack'), 'report', '-p', p) and ''); one('gcdump', lambda p: heap(p, 'cost') and '')
    for kind in ('Mini', 'Heap', 'Full'): one('dump ' + kind, lambda p: run(tool('dotnet-dump'), 'collect', '-p', p, '--type', kind, '-o', out(kind + '.dmp')) and mb(out(kind + '.dmp')))
def crash():
    """What is left when a program dies: an exception nobody caught, and a kill."""
    for kind, value in (('no setting', None), ('Mini', '1'), ('Heap', '2'), ('Full', '4')):
        name = os.path.join(TMP, f'crash-{kind[:2]}.%p'); env = dict(os.environ) if value is None else dict(os.environ, DOTNET_DbgEnableMiniDump='1', DOTNET_DbgMiniDumpType=value, DOTNET_DbgMiniDumpName=name); w = time.time(); r = subprocess.run([APP, 'crash'], capture_output=True, text=True, env=env); files = [f for f in os.listdir(TMP) if f.startswith(f'crash-{kind[:2]}.')]
        say(f'{kind}: exit code {r.returncode} (in a shell {128 - r.returncode if r.returncode < 0 else r.returncode}), {time.time() - w:.1f} s, dump {mb(os.path.join(TMP, files[0])) if files else "none"}'); last = files[0] if files else None
        if kind == 'Heap' and last: say(analyze(os.path.join(TMP, last), 'pe')[-900:])
def secrets():
    """What a stranger finds in a dump."""
    with App('secrets') as a:
        full = os.path.join(TMP, 'secrets.dmp'); run(tool('dotnet-dump'), 'collect', '-p', a.pid, '--type', 'Heap', '-o', full); data = open(full, 'rb').read()
        for word in ('Password=Winter2026!', 'Bearer '): say(f'  "{word}": {data.count(word.encode("utf-16-le"))} times in {mb(full)}, first text: {data[(i := data.find(word.encode("utf-16-le"))):i + 90].decode("utf-16-le", "replace").split(chr(0))[0]}')
def limit():
    """A limit for the collector (as in a container, where it takes 75 % of the limit), and memory that it doesn't know."""
    for kind, env in (('managed', {'DOTNET_GCHeapHardLimit': hex(300_000_000)}), ('native', {'DOTNET_GCHeapHardLimit': hex(300_000_000)})):
        p = subprocess.Popen([APP, 'fill', kind], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, env=dict(os.environ, **env)); lines = []
        for l in p.stdout:
            lines.append(l.rstrip())
            if l.startswith('1500 MB'): p.kill()
        p.wait(); say(f'{kind}: exit code {p.returncode}'); say('   ' + '\n   '.join(lines[:4] + ['…'] + lines[-4:]))

HELPERS = ('reader', 'tool', 'run', 'say', 'mb', 'answer', 'counters', 'samples', 'folded', 'leaves', 'tree', 'trace', 'heap', 'types', 'analyze')
JOBS = {k: v for k, v in list(globals().items()) if callable(v) and getattr(v, '__module__', '') == '__main__' and k.islower() and k not in HELPERS}
if __name__ == '__main__':
    for name in sys.argv[1:] or JOBS: say(f'== {name}'); JOBS[name]()
