#!/usr/bin/env python3
"""Bicep without an Azure account: python3 run.py [build] [mistakes] [order] [diff] [names]

Wants `bicep` (or its path in BICEP). Nothing is deployed: it's all done by the compiler and by `bicep snapshot`.
"""
import json, os, re, shutil, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
BICEP = os.environ.get("BICEP", "bicep")
WHERE = ["--subscription-id", "00000000-0000-0000-0000-000000000000", "--resource-group", "rg-shop", "--location", "westeurope"]


def bicep(*args, cwd=None):
    r = subprocess.run([BICEP, *args], cwd=cwd, capture_output=True, text=True)
    return r.returncode, r.stdout, r.stderr


class Copy:
    def __enter__(self):
        self.dir = tempfile.mkdtemp(prefix="uth-bicep-")
        for f in ("main.bicep", "dev.bicepparam", "prod.bicepparam"):
            shutil.copy(f"{HERE}/shop/{f}", self.dir)
        return self

    def __exit__(self, *_):
        shutil.rmtree(self.dir)

    def edit(self, old, new, file="main.bicep"):
        p = f"{self.dir}/{file}"
        s = open(p).read()
        assert old in s, old
        open(p, "w").write(s.replace(old, new, 1))


def build():
    with Copy() as c:
        t = time.time(); bicep("build", "main.bicep", "--outfile", "main.json", cwd=c.dir); sec = time.time() - t
        lines = lambda f: sum(1 for l in open(f"{c.dir}/{f}") if l.strip())
        arm = json.load(open(f"{c.dir}/main.json"))
        print(f"build: {sec:.1f} s; main.bicep {lines('main.bicep')} lines, {os.path.getsize(c.dir + '/main.bicep')} bytes; as ARM JSON {lines('main.json')} lines, {os.path.getsize(c.dir + '/main.json')} bytes; {len(arm['resources'])} resources")
        web = next(r for r in (arm["resources"] if isinstance(arm["resources"], list) else arm["resources"].values()) if r["type"] == "Microsoft.Web/sites")
        print("one line in Bicep:  serverFarmId: plan.id")
        print("the same in JSON:   ", json.dumps({"serverFarmId": web["properties"]["serverFarmId"]}))
        print("                    ", "dependsOn:", len(web["dependsOn"]), "entries, written by the compiler")


MISTAKES = [
    ("a typo in a property", "httpsOnly: true", "httpOnly: true"),
    ("text instead of yes or no", "httpsOnly: true", "httpsOnly: 'true'"),
    ("something is missing", "  kind: 'StorageV2'\n", ""),
    ("a name that doesn't exist", "serverFarmId: plan.id", "serverFarmId: plann.id"),
    ("a value that doesn't exist", "minTlsVersion: '1.2'\n      health", "minTlsVersion: '1.4'\n      health"),
    ("two that wait for each other", "properties: { reserved: true }", "properties: { reserved: true, hostingEnvironmentProfile: { id: web.id } }"),
    ("a key as an output", "output url", "output key string = files.listKeys().keys[0].value\noutput url"),
    ("a password in the code", "param env string", "param env string\n\n@secure()\nparam password string = 'Summer2026!'\noutput length int = length(password)"),
    ("an environment that isn't planned", None, ("dev.bicepparam", "param env = 'dev'", "param env = 'test'")),
    ("a parameter without a value", None, ("dev.bicepparam", "param dbAdmins = { name: 'shop-db-admins', objectId: '11111111-1111-1111-1111-111111111111' }\n", "")),
    ("a size that doesn't exist", "'P0v3'", "'P0v33'"),
    ("a .NET that doesn't exist", "DOTNETCORE|10.0", "DOTNETCORE|10.7"),
    ("the wrong role", "ba92f5b4-2d11-453d-a403-e96b0029c9fe", "ba92f5b4-2d11-453d-a403-e96b0029c9ff"),
    ("a name that somebody has already", "name: 'app-${name}'", "name: 'app-shop'"),
]


def mistakes():
    for title, old, new in MISTAKES:
        with Copy() as c:
            if old is None:
                c.edit(new[1], new[2], new[0])
                code, _, err = bicep("build-params", "dev.bicepparam", "--stdout", cwd=c.dir)
            else:
                c.edit(old, new)
                code, _, err = bicep("build", "main.bicep", "--stdout", cwd=c.dir)
            m = re.search(r"\) : (\w+) ([\w-]+): (.*)", err)
            print(f"{title:36}", f"{m[1]:7} {m[2]:40} {'build stops' if code else 'build goes on':13} {m[3][:230]}" if m else "nothing. Azure has to notice it.")


def resources(arm):
    r = arm["resources"]
    return r if isinstance(r, list) else list(r.values())


def order():
    with Copy() as c:
        bicep("build", "main.bicep", "--outfile", "main.json", cwd=c.dir)
        rs = json.load(open(f"{c.dir}/main.json"))["resources"]  # name in the Bicep file → resource
        done = []
        while len(done) < len(rs):
            now = [n for n in rs if n not in done and all(d in done for d in rs[n].get("dependsOn", []))]
            print(f"wave {len(WAVES) + 1}:", ", ".join(f"{n} ({rs[n]['type'].split('/')[-1]})" for n in now))
            WAVES.append(now); done += now


WAVES = []


def diff():
    changes = [
        ("more capacity", "capacity: prod ? 2 : 1", "capacity: prod ? 2 : 3"),
        ("another name for the database", "name: 'orders'", "name: 'orders-eu'"),
        ("a line has been deleted", "    httpsOnly: true\n", ""),
    ]
    for title, old, new in changes:
        with Copy() as c:
            bicep("snapshot", "dev.bicepparam", "--mode", "overwrite", *WHERE, cwd=c.dir)
            c.edit(old, new)
            code, o, e = bicep("snapshot", "dev.bicepparam", "--mode", "validate", *WHERE, cwd=c.dir)
            text = re.sub(r"\x1b\[[0-9;]*m", "", o + e)
            print(f"--- {title}: exit code {code}")
            print("\n".join(l for l in text.splitlines() if re.match(r"\s*[-+~] |\s*Resource changes|\s*[-+~]", l))[:1200])


def names():
    seen = {}
    for env in ("dev", "dev", "prod"):
        with Copy() as c:
            bicep("snapshot", f"{env}.bicepparam", "--mode", "overwrite", *WHERE, cwd=c.dir)
            for r in json.load(open(f"{c.dir}/{env}.snapshot.json"))["predictedResources"]:
                if r["type"].endswith(("storageAccounts", "roleAssignments", "sites", "serverfarms")):
                    print(env, r["type"].split("/")[-1], r["name"].split("/")[-1], json.dumps(r.get("sku", "")))


JOBS = dict(build=build, mistakes=mistakes, order=order, diff=diff, names=names)
if __name__ == "__main__":
    for j in sys.argv[1:] or JOBS:
        print(f"===== {j}"); JOBS[j]()
