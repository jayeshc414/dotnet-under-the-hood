#!/usr/bin/env python3
"""What takes the time when a function starts from nothing: python3 run.py [rounds] [cpus]     (cpus: 1 or 2, else all of them)

Wants Docker, the .NET 10 SDK and the image mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0 (1.3 GB).
From `docker run` to the first answer. In Azure, finding a machine and fetching your package come on top.
"""
import datetime, http.server, json, os, shutil, statistics, subprocess, sys, tempfile, threading, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
IMAGE, NAME, PORT, SERVICES = "mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0", "uth-cold", 8097, 8098
WAIT = {"/token": 0.4, "/secrets": 0.15, "/products": 0.3, "/invoice": 0.6, "/mail": 0.4, "/queue": 0.01}
PRODUCTS = json.dumps([{"id": i, "name": f"Product number {i}", "price": 9.9 + i % 90} for i in range(120_000)]).encode()


class Service(http.server.BaseHTTPRequestHandler):
    protocol_version, disable_nagle_algorithm, wbufsize = "HTTP/1.1", True, -1

    def answer(self):
        self.rfile.read(int(self.headers.get("Content-Length") or 0))
        time.sleep(next(w for p, w in WAIT.items() if self.path.startswith(p)))
        body = PRODUCTS if self.path == "/products" else b"value"
        self.send_response(200); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)

    do_GET = do_POST = answer
    def log_message(self, *a): pass


def sh(*a, ok=True):
    r = subprocess.run(a, capture_output=True, text=True)
    if ok and r.returncode:
        raise SystemExit(f"{' '.join(a)}\n{r.stdout[-1500:]}{r.stderr[-800:]}")
    return r.stdout.strip()


def when(s):
    s = s.rstrip("Z"); head, _, frac = s.partition(".")
    return datetime.datetime.fromisoformat(head).replace(tzinfo=datetime.timezone.utc).timestamp() + float("0." + (frac or "0"))


opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
def call():
    t = time.time()
    with opener.open(urllib.request.Request(f"http://127.0.0.1:{PORT}/api/payments", data=b"{}", method="POST"), timeout=30) as r:
        return json.load(r), time.time() - t


def start(folder, mode, cpus=None):
    sh("docker", "rm", "-f", NAME, ok=False)
    t0 = time.time()
    sh("docker", "run", "-d", "--name", NAME, "-p", f"{PORT}:80", "--add-host", "services:host-gateway", "-v", f"{folder}:/home/site/wwwroot:ro",
       "-e", "AzureWebJobsScriptRoot=/home/site/wwwroot", "-e", f"SERVICES=http://services:{SERVICES}", "-e", f"START={mode}", "-e", "AzureWebJobsSecretStorageType=files", *(["--cpus", cpus] if cpus else []), IMAGE)
    while True:
        try: first, _ = call(); break
        except Exception:
            if time.time() - t0 > 60: raise SystemExit(sh("docker", "logs", "--tail", "40", NAME))
            time.sleep(0.02)
    total = time.time() - t0
    warm = statistics.median(call()[1] for _ in range(9))
    p = {k: when(first[k]) - t0 for k in ("process", "main", "built", "began", "done")}
    return total, p, [(s["name"], when(s["from"]) - t0, when(s["to"]) - t0) for s in first["steps"]], warm, first["prices"]


if __name__ == "__main__":
    rounds = int(sys.argv[1]) if len(sys.argv) > 1 else 5; cpus = sys.argv[2] if len(sys.argv) > 2 else None
    server = http.server.ThreadingHTTPServer(("0.0.0.0", SERVICES), Service); threading.Thread(target=server.serve_forever, daemon=True).start()
    out = tempfile.mkdtemp(prefix="uth-cold-")
    try:
        for name, more in (("plain", []), ("r2r", ["-r", "linux-x64", "--self-contained", "false", "-p:PublishReadyToRun=true"])):
            shutil.copytree(f"{HERE}/fn", f"{out}/src-{name}", ignore=shutil.ignore_patterns("bin", "obj"))
            sh("dotnet", "publish", f"{out}/src-{name}", "-c", "Release", "-o", f"{out}/{name}", "--nologo", "-v", "q", *more); os.chmod(f"{out}/{name}", 0o755)
        os.chmod(out, 0o755)
        start(f"{out}/plain", "needed")                                      # the image has to be in memory once, that isn't the subject
        print(f"  {'':<28}{'first answer':>12}   {'slowest':>7}{'your start-up':>16}{'the request':>14}{'warm':>9}")
        for title, folder, mode in (("everything at the start", "plain", "before"), ("… at the same time", "plain", "together"), ("only what's needed", "plain", "needed"), ("… and already on its way", "plain", "early"), ("… and compiled ahead", "r2r", "early")):
            runs = sorted((start(f"{out}/{folder}", mode, cpus) for _ in range(rounds)), key=lambda r: r[0]); total, p, steps, warm, prices = runs[len(runs) // 2]
            print(f"  {title:<28}{total:>10.2f} s {runs[-1][0]:>7.2f} s{p['built'] - p['main']:>14.2f} s{p['done'] - p['began']:>12.2f} s{warm * 1000:>6.0f} ms", flush=True)
            line = [("the host and .NET", 0, p["main"])] + steps + [("the host again, first trip", p["built"], p["began"]), ("the request", p["began"], p["done"])]
            for n, a, b in sorted(line, key=lambda x: x[1]): print(f"      {a:5.2f} to {b:5.2f} s  {n}")
    finally:
        sh("docker", "rm", "-f", NAME, ok=False); server.shutdown(); shutil.rmtree(out, ignore_errors=True)
