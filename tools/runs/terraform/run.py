#!/usr/bin/env python3
"""What Terraform does with a small shop made of containers: python3 run.py [first] [change] [drift] [rename] [count] [secrets] [two] [stale] [adopt] [guard]
And what it notices in ./azure without an account and without Docker: python3 run.py azure

Wants Docker, `terraform` (or its path in TERRAFORM) and the images postgres:18-alpine and busybox:1.37.
Each job works in a folder of its own, with names of its own, and clears up at the end.
"""
import json, os, re, shutil, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
TF = os.environ.get("TERRAFORM", "terraform")
ENV = {**os.environ, "CHECKPOINT_DISABLE": "1", "TF_IN_AUTOMATION": "1", "TF_CLI_ARGS": "-no-color"}


def sh(*args, cwd=None, ok=True):
    r = subprocess.run(args, cwd=cwd, env=ENV, capture_output=True, text=True)
    if ok and r.returncode:
        raise SystemExit(f"{' '.join(args)}\n{r.stdout[-1500:]}\n{r.stderr[-1500:]}")
    return r


class Shop:
    """A copy of ./shop with its own state."""

    def __init__(self, job, folder=None):
        self.prefix = f"uth-tf-{job}"
        self.dir = folder or tempfile.mkdtemp(prefix=f"uth-tf-{job}-")
        for f in os.listdir(f"{HERE}/shop"):
            if f.endswith(".tf"):
                shutil.copy(f"{HERE}/shop/{f}", self.dir)
        self.edit("main.tf", 'default = "uth-tf"', f'default = "{self.prefix}"')
        t = time.time()
        sh(TF, "init", cwd=self.dir)
        self.init = time.time() - t

    def edit(self, file, old, new, count=1):
        p = f"{self.dir}/{file}"
        s = open(p).read()
        assert s.count(old) >= 1, (file, old)
        open(p, "w").write(s.replace(old, new) if count == 0 else s.replace(old, new, count))

    def add(self, file, text):
        open(f"{self.dir}/{file}", "w").write(text)

    def plan(self, *args, show=()):
        """The plan as Terraform sees it: the summary, and what happens to each part."""
        r = sh(TF, "plan", "-out=tfplan", *args, cwd=self.dir, ok=False)
        if r.returncode == 1:
            return "ERROR: " + first_error(r.stderr), []
        text = r.stdout
        summary = re.search(r"^(Plan: .*|No changes\..*)$", text, re.M)
        lines = [m.strip() for m in re.findall(r"^  # .*$", text, re.M)]
        extra = [l.strip() for l in text.splitlines() if any(s in l for s in show)]
        return (summary[1] if summary else text.strip()[-200:]), lines + extra

    def apply(self, *args, ok=True):
        t = time.time()
        r = sh(TF, "apply", "-auto-approve", *args, cwd=self.dir, ok=ok)
        return r, time.time() - t

    def sql(self, text):
        for _ in range(60):
            r = sh("docker", "exec", f"{self.prefix}-db", "psql", "-h", "localhost", "-U", "postgres", "-tAc", text, ok=False)
            if r.returncode == 0 or "does not exist" in r.stderr:
                return (r.stdout.strip() or r.stderr.strip().splitlines()[0])
            time.sleep(0.5)
        return r.stderr.strip()

    def destroy(self):
        for f in os.listdir(self.dir):
            if f.endswith(".tf"):
                p = f"{self.dir}/{f}"
                s = open(p).read().replace("prevent_destroy = true", "prevent_destroy = false")
                open(p, "w").write(s)
        sh(TF, "destroy", "-auto-approve", cwd=self.dir, ok=False)
        left = sh("docker", "ps", "-aq", "--filter", f"name={self.prefix}-").stdout.split()
        if left:
            sh("docker", "rm", "-f", *left, ok=False)
        for v in sh("docker", "volume", "ls", "-q", "--filter", f"name={self.prefix}-").stdout.split():
            sh("docker", "volume", "rm", "-f", v, ok=False)
        sh("docker", "network", "rm", f"{self.prefix}-net", ok=False)
        shutil.rmtree(self.dir, ignore_errors=True)


def first_error(text):
    lines = [re.sub(r"^[│╷╵ ]+", "", l).strip() for l in text.splitlines()]
    lines = [l for l in lines if l]
    i = next((i for i, l in enumerate(lines) if l.startswith("Error:")), 0)
    return " | ".join(lines[i:i + 7])[:600]


def out(job, *a):
    print(f"[{job}]", *a, flush=True)


def first(job):
    s = Shop(job)
    try:
        t = time.time(); p = s.plan(); out(job, f"init {s.init:.1f} s, plan {time.time() - t:.1f} s:", p[0])
        t0 = None; at = {}
        r = sh(TF, "apply", "-auto-approve", "-json", cwd=s.dir)
        for l in r.stdout.splitlines():
            m = json.loads(l)
            if m["type"] in ("apply_start", "apply_complete"):
                x = time.mktime(time.strptime(m["@timestamp"][:19], "%Y-%m-%dT%H:%M:%S")) + float("0" + m["@timestamp"][19:26])
                t0 = t0 or x
                at.setdefault(m["hook"]["resource"]["addr"], []).append(round((x - t0) * 1000))
        for k, v in at.items():
            out(job, f"{k:32} from {v[0]:5} to {v[-1]:5} ms")
        t = time.time(); p = s.plan(); out(job, f"once more, {time.time() - t:.1f} s:", p[0])
        t = time.time(); r, sec = s.apply(); out(job, f"apply without a change: {sec:.1f} s:", re.search(r"Apply complete.*", r.stdout)[0])
    finally:
        s.destroy()


def change(job):
    s = Shop(job)
    try:
        s.apply()
        s.sql("CREATE TABLE orders AS SELECT g AS id FROM generate_series(1, 500) g")
        out(job, "orders:", s.sql("SELECT count(*) FROM orders"))
        out(job, "log level →", *s.plan("-var=log_level=debug", show=["forces replacement"]))
        s.edit("main.tf", 'name = "${var.prefix}-orders"', 'name = "${var.prefix}-orders-eu"')
        out(job, "another name for the volume →", *s.plan(show=["forces replacement"]))
        s.edit("main.tf", '-orders-eu"\n}', '-orders-eu"\n\n  lifecycle {\n    prevent_destroy = true\n  }\n}')
        out(job, "with prevent_destroy →", *s.plan())
        s.edit("main.tf", "prevent_destroy = true", "prevent_destroy = false")
        r, sec = s.apply()
        out(job, "applied without it:", re.search(r"Apply complete.*", r.stdout)[0], "| orders:", s.sql("SELECT count(*) FROM orders"))
    finally:
        s.destroy()


def drift(job):
    s = Shop(job)
    try:
        s.apply()
        code = lambda: sh(TF, "plan", "-detailed-exitcode", cwd=s.dir, ok=False).returncode
        out(job, "nothing changed: exit code", code())
        sh("docker", "rm", "-f", f"{s.prefix}-delhi")
        out(job, "one shop deleted by hand →", *s.plan(), "| exit code", code())
        s.apply()
        sh("docker", "run", "-d", "--name", f"{s.prefix}-extra", "--network", f"{s.prefix}-net", "busybox:1.37", "sleep", "1d")
        out(job, "one more container by hand →", *s.plan(), "| exit code", code())
        sh("docker", "update", "--memory", "64m", "--memory-swap", "64m", f"{s.prefix}-berlin")
        out(job, "less memory by hand →", *s.plan(show=["memory"]), "| exit code", code())
    finally:
        s.destroy()


def rename(job):
    s = Shop(job)
    try:
        s.apply()
        s.edit("main.tf", 'resource "docker_container" "db"', 'resource "docker_container" "database"')
        s.edit("main.tf", "docker_container.db.name", "docker_container.database.name")
        out(job, "another name in the code →", *s.plan())
        s.add("moved.tf", "moved {\n  from = docker_container.db\n  to   = docker_container.database\n}\n")
        out(job, "with a moved block →", *s.plan())
    finally:
        s.destroy()


def count(job):
    for kind in ("for_each", "count"):
        s = Shop(f"{job}{len(kind)}")
        try:
            if kind == "count":
                s.edit("main.tf", "for_each = toset(var.cities)", "count = length(var.cities)")
                s.edit("main.tf", "${each.key}", "${var.cities[count.index]}")
            s.apply()
            out(job, kind, "without the first city →", *s.plan('-var=cities=["delhi","boston"]', show=["forces replacement"]))
        finally:
            s.destroy()


def secrets(job):
    s = Shop(job)
    try:
        s.apply()
        state = open(f"{s.dir}/terraform.tfstate").read()
        shown = sh(TF, "state", "show", "random_password.db", cwd=s.dir).stdout
        pw = json.loads(state)["resources"]
        pw = next(r for r in pw if r["type"] == "random_password")["instances"][0]["attributes"]["result"]
        out(job, "terraform state show:", re.search(r"result\s+=.*", shown)[0])
        out(job, f"the password in the state file: {state.count(pw)} times in plain text, for example …{pw[-4:]}; the file has {len(state)} bytes")
        out(job, "readable for everybody with access to the file; mode", oct(os.stat(f"{s.dir}/terraform.tfstate").st_mode & 0o777))
    finally:
        s.destroy()


def two(job):
    s = Shop(job)
    other = tempfile.mkdtemp(prefix="uth-tf-other-")
    try:
        a = subprocess.Popen([TF, "apply", "-auto-approve"], cwd=s.dir, env=ENV, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        time.sleep(2.5)
        r, _ = s.apply(ok=False)
        out(job, "the same state, at the same time →", f"exit {r.returncode}:", first_error(r.stderr))
        a.wait()
        out(job, "the first one:", re.search(r"Apply complete.*", a.stdout.read())[0])
        o = Shop(job, other)
        out(job, "a colleague without the state →", o.plan()[0])
        r, _ = o.apply(ok=False)
        out(job, "and applies:", f"exit {r.returncode}:", first_error(r.stderr))
    finally:
        s.destroy()
        shutil.rmtree(other, ignore_errors=True)


def stale(job):
    s = Shop(job)
    try:
        s.apply()
        out(job, "the plan in the morning:", s.plan("-var=log_level=debug")[0])
        shutil.copy(f"{s.dir}/tfplan", f"{s.dir}/morning")
        s.apply('-var=cities=["berlin","delhi"]')
        r = sh(TF, "apply", "morning", cwd=s.dir, ok=False)
        out(job, "applied in the afternoon, after somebody else →", f"exit {r.returncode}:", first_error(r.stderr))
        doc = json.loads(sh(TF, "show", "-json", "morning", cwd=s.dir).stdout)
        out(job, "the plan as JSON:", [(c["address"], c["change"]["actions"]) for c in doc["resource_changes"] if c["change"]["actions"] != ["no-op"]])
    finally:
        s.destroy()


def adopt(job):
    s = Shop(job)
    old = f"{s.prefix}-by-hand"
    try:
        sh("docker", "volume", "create", old)
        s.add("import.tf", f'import {{\n  to = docker_volume.old\n  id = "{old}"\n}}\n')
        r = sh(TF, "plan", "-generate-config-out=old.tf", "-target=docker_volume.old", cwd=s.dir, ok=False)
        out(job, "a volume made by hand →", re.search(r"Plan:.*", r.stdout)[0] if "Plan:" in r.stdout else first_error(r.stderr))
        out(job, "written by Terraform:", " ".join(open(f"{s.dir}/old.tf").read().split())[:300])
        s.apply()
        out(job, "afterwards →", s.plan()[0])
        os.remove(f"{s.dir}/import.tf"); os.remove(f"{s.dir}/old.tf")
        out(job, "taken out of the code →", *s.plan())
        s.add("removed.tf", "removed {\n  from = docker_volume.old\n  lifecycle {\n    destroy = false\n  }\n}\n")
        out(job, "with a removed block →", *s.plan())
        s.apply()
        out(job, "still there:", sh("docker", "volume", "ls", "-q", "--filter", f"name={old}").stdout.strip())
    finally:
        s.destroy()


def guard(job):
    """prevent_destroy is part of the block. What if the whole block is deleted?"""
    s = Shop(job)
    try:
        s.add("extra.tf", f'resource "docker_volume" "extra" {{\n  name = "{s.prefix}-extra"\n  lifecycle {{\n    prevent_destroy = true\n  }}\n}}\n')
        s.apply("-target=docker_volume.extra")
        s.edit("extra.tf", f'"{s.prefix}-extra"', f'"{s.prefix}-other"')
        out(job, "another name →", s.plan("-target=docker_volume.extra")[0][:120])
        os.remove(f"{s.dir}/extra.tf")
        out(job, "the whole block deleted →", *s.plan("-target=docker_volume.extra"))
    finally:
        s.destroy()


MISTAKES = [  # the same ones as in ../bicep/run.py
    ("a typo in a property", "https_only          = true", "http_only           = true"),
    ("text instead of yes or no", "https_only          = true", 'https_only          = "true"'),
    ("something is missing", '  account_tier             = "Standard"\n', ""),
    ("a name that doesn't exist", "azurerm_service_plan.shop.id", "azurerm_service_plan.shopp.id"),
    ("a value that doesn't exist", 'site_config {\n    minimum_tls_version = "1.2"', 'site_config {\n    minimum_tls_version = "1.4"'),
    ("two that wait for each other", 'os_type             = "Linux"', 'os_type             = "Linux"\n  tags                = { app = azurerm_linux_web_app.shop["berlin"].name }'),
    ("a key as an output", 'output "urls" {', 'output "key" {\n  value = azurerm_storage_account.files.primary_access_key\n}\n\noutput "urls" {'),
    ("a password in the code", 'locals {', 'variable "password" {\n  type      = string\n  default   = "Summer2026!"\n  sensitive = true\n}\n\nlocals {'),
    ("an environment that isn't planned", None, ('env             = "prod"', 'env             = "test"')),
    ("a parameter without a value", None, ('  admins_id       = "11111111-1111-1111-1111-111111111111"\n', "")),
    ("a size that doesn't exist", '"P0v3"', '"P0v33"'),
    ("a .NET that doesn't exist", 'dotnet_version = "10.0"', 'dotnet_version = "10.7"'),
    ("the wrong role", "ba92f5b4-2d11-453d-a403-e96b0029c9fe", "ba92f5b4-2d11-453d-a403-e96b0029c9ff"),
    ("a name that somebody has already", 'name                = "shop-${each.key}-${var.env}"', 'name                = "shop"'),
]


def azure(job):
    d = tempfile.mkdtemp(prefix="uth-tf-azure-")
    shutil.copytree(f"{HERE}/azure", d, dirs_exist_ok=True)
    try:
        sh(TF, "init", cwd=d)
        main, test = open(f"{d}/main.tf").read(), open(f"{d}/tests/shop.tftest.hcl").read()
        for title, old, new in [("nothing", "", "")] + MISTAKES:
            m = main if old is None else main.replace(old, new, 1) if old else main
            t = test.replace(*new, 1) if old is None else test
            assert (m, t) != (main, test) or not old and old is not None, title
            open(f"{d}/main.tf", "w").write(m); open(f"{d}/tests/shop.tftest.hcl", "w").write(t)
            start = time.time(); v = sh(TF, "validate", cwd=d, ok=False); sec = time.time() - start
            if v.returncode:
                out(job, f"{title:36} validate, {sec:.1f} s: {first_error(v.stderr)[:260]}")
                continue
            start = time.time(); r = sh(TF, "test", cwd=d, ok=False); sec = time.time() - start
            out(job, f"{title:36} " + (f"test, {sec:.1f} s: {first_error(r.stderr or r.stdout)[:260]}" if r.returncode else f"not noticed ({sec:.1f} s)"))
    finally:
        shutil.rmtree(d, ignore_errors=True)


JOBS = dict(first=first, change=change, drift=drift, rename=rename, count=count, secrets=secrets, two=two, stale=stale, adopt=adopt, guard=guard, azure=azure)
if __name__ == "__main__":
    for j in sys.argv[1:] or JOBS:
        JOBS[j](j)
