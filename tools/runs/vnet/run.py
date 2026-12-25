#!/usr/bin/env python3
"""One name, several answers: python3 run.py [dns] [plan]

Wants Docker, the .NET 10 SDK, and the images coredns/coredns and mcr.microsoft.com/dotnet/aspnet:10.0.
A private network (10.0.0.0/16) and "the internet" (203.0.113.0/24, set aside for examples) are Docker networks.
CoreDNS answers like Azure's DNS, with the private zones linked or not.
"""
import os, shutil, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
NET, PUB, P = "uth-vnet", "uth-internet", "uth-vnet-"
DOTNET, COREDNS = "mcr.microsoft.com/dotnet/aspnet:10.0", os.environ.get("COREDNS", "coredns/coredns:1.13.1")

ZONE = "{zone} {{\n  file /dns/{file}\n}}\n"


def sh(*a, ok=True):
    r = subprocess.run(a, capture_output=True, text=True)
    if ok and r.returncode:
        raise SystemExit(f"{' '.join(a)}\n{r.stdout[-800:]}{r.stderr[-800:]}")
    return r.stdout


def clean():
    ids = sh("docker", "ps", "-aq", "--filter", f"name={P}").split()
    if ids:
        sh("docker", "rm", "-f", *ids)
    for n in (NET, PUB):
        sh("docker", "network", "rm", n, ok=False)


def dns(app):
    d = tempfile.mkdtemp(prefix="uth-vnet-"); shutil.copytree(f"{HERE}/dns", f"{d}/dns")
    clean()
    try:
        sh("docker", "network", "create", "--subnet", "10.0.0.0/16", NET)
        sh("docker", "network", "create", "--subnet", "203.0.113.0/24", PUB)
        run = lambda name, net, ip, *a, image=DOTNET, more=(): sh("docker", "run", "-d", "--name", P + name, "--network", net, "--ip", ip, "-v", f"{app}:/app:ro", *more, image, *a)
        server = lambda name, net, ip, how: run(name, net, ip, "dotnet", "/app/app.dll", "server", how)
        server("sql-public", PUB, "203.0.113.10", "open")
        server("partner", PUB, "203.0.113.20", "open")
        server("sql-private", NET, "10.0.2.4", "open")
        server("blob-private", NET, "10.0.2.5", "open")
        time.sleep(1.5)

        def ask(title, corefile, hosts, inside=True):
            open(f"{d}/dns/Corefile", "w").write(corefile)
            sh("docker", "rm", "-f", P + "dns", P + "app", ok=False)
            run("dns", NET, "10.0.0.53", "-conf", "/dns/Corefile", image=COREDNS, more=("-v", f"{d}/dns:/dns:ro"))
            sh("docker", "network", "connect", "--ip", "203.0.113.53", PUB, P + "dns")
            time.sleep(0.7)
            sh("docker", "create", "--name", P + "app", "--network", NET if inside else PUB, "--ip", "10.0.1.9" if inside else "203.0.113.99",
               "--dns", "10.0.0.53" if inside else "203.0.113.53", "-v", f"{app}:/app:ro", DOTNET, "dotnet", "/app/app.dll", "ask", *hosts)
            if inside:
                sh("docker", "network", "connect", "--ip", "203.0.113.77", PUB, P + "app")
            print(f"\n{title}\n" + sh("docker", "start", "-a", P + "app").rstrip(), flush=True)

        zone = lambda name, file: ZONE.format(zone=name, file=file)
        SQL, BLOB = "privatelink.database.windows.net", "privatelink.blob.windows.net"
        base = zone("windows.net", "public.zone")
        world = base + zone(SQL, "sql-public.zone") + zone(BLOB, "blob-public.zone")
        linked = base + zone(SQL, "sql.zone") + zone(BLOB, "blob-public.zone")
        both = base + zone(SQL, "sql.zone") + zone(BLOB, "blob.zone")
        name = ["shop-sql.database.windows.net"]
        ask("1. a private endpoint, but the private zone isn't linked with the network", world, name)
        sh("docker", "rm", "-f", P + "sql-public"); server("sql-public", PUB, "203.0.113.10", "closed"); time.sleep(1.2)
        ask("2. the same, and the public door has been closed", world, name)
        ask("3. the zone is linked", linked, name)
        ask("4. from outside, from your laptop", world, name, inside=False)
        ask("5. a zone for storage as well: ours is in it, the partner's isn't", both, ["shopfiles.blob.windows.net", "partnerfiles.blob.windows.net"])
        # what NxDomainRedirect does: if the private zone doesn't know the name, ask the public one
        fall = f'{BLOB} {{\n  template IN A partnerfiles.{BLOB} {{\n    answer "{{{{ .Name }}}} 300 IN A 203.0.113.20"\n  }}\n  file /dns/blob.zone\n}}\n'
        ask("6. with “fallback to internet” on the link", base + zone(SQL, "sql.zone") + fall, ["shopfiles.blob.windows.net", "partnerfiles.blob.windows.net"])
    finally:
        clean(); shutil.rmtree(d, ignore_errors=True)


def plan(app):
    print(sh("dotnet", f"{app}/app.dll", "plan"))


if __name__ == "__main__":
    app = tempfile.mkdtemp(prefix="uth-vnet-app-")
    try:
        sh("dotnet", "publish", f"{HERE}/app", "-c", "Release", "-o", app, "--nologo", "-v", "q")
        os.chmod(app, 0o755)
        for j in sys.argv[1:] or ["dns", "plan"]:
            {"dns": dns, "plan": plan}[j](app)
    finally:
        shutil.rmtree(app, ignore_errors=True)
