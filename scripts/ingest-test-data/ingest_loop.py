"""Runs the new ingestion pipeline end to end against anonymised zips, and reports what it did.

    python3 -I ingest_loop.py run <data dir> [--folders census,ks2] [--no-replays] [--reimport-gias]
    python3 -I ingest_loop.py down      # stop the test containers (keeps the database volume, so GIAS is kept)
    python3 -I ingest_loop.py purge     # remove the test containers and the database volume

Each run:

1. Builds the Worker and harness.cs from the working tree, so it tests whatever code you have checked out.
2. Starts Postgres (postgres:18) and Azurite (azurite:3.35.0) in Podman, on their own ports and names, so your dev
   database and Azurite aren't touched. Applies the EF migrations.
3. Empties every table except GIAS and the migrations history, drops the Hangfire schema, and starts Azurite empty.
   GIAS is imported from the public GIAS API on the first run (or with --reimport-gias) and kept between runs.
4. Starts the real Worker, with the Local environment's behaviour but none of your User Secrets.
5. History: uploads each zip to <folder>/upload/ in the order the old pipeline processed it, one at a time, enqueues
   the poll job straight away rather than waiting for the minute, and waits for the zip to finish. Each zip has an
   expected outcome, worked out from what has happened so far (maturity rule, pupil premium recency, duplicates)
   and from the zip (a census or pupil premium year that isn't two consecutive years, more than one data file).
6. Replays: replays the latest zip of each dataset (should succeed) and zips that should now be refused (an
   earlier maturity, an older pupil premium file), checking that the data and prepared downloads haven't changed.
7. Writes reports to <data dir>/results/<time>-<commit>/ and compares them with the previous run.

It exits with 1 if any zip didn't do what was expected or a replay changed data. Results can contain values from the
data (errors can quote rows), so they're kept in the data dir.

On macOS, the run stops the Mac sleeping while it's running (with caffeinate), as a full run takes hours. Closing the
lid still sleeps it.
"""

from __future__ import annotations

import argparse
import csv
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import time
import zipfile
from datetime import datetime
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
HARNESS_CS = Path(__file__).resolve().parent / "harness.cs"
WORKER_PROJECT = REPO / "src" / "DfE.GIAP.Worker"
CORE_PROJECT = REPO / "src" / "DfE.GIAP.Core"

PODMAN = os.environ.get("PODMAN") or shutil.which("podman") or "/opt/podman/bin/podman"
PG_CONTAINER = "giap-ingest-test-postgres"
PG_VOLUME = "giap-ingest-test-pgdata"
PG_IMAGE = "docker.io/library/postgres:18"
PG_PORT = int(os.environ.get("INGEST_TEST_PG_PORT", "55432"))
AZURITE_CONTAINER = "giap-ingest-test-azurite"
AZURITE_IMAGE = "mcr.microsoft.com/azure-storage/azurite:3.35.0"
AZURITE_PORT = int(os.environ.get("INGEST_TEST_AZURITE_PORT", "55000"))

PG_CONNECTION = f"Host=127.0.0.1;Port={PG_PORT};Username=postgres;Password=postgres;Database=giap"
# Azurite's well-known development account
STORAGE_CONNECTION = (
    "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;"
    "AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;"
    f"BlobEndpoint=http://127.0.0.1:{AZURITE_PORT}/devstoreaccount1"
)

GIAS_TABLES = {"local_authorities", "establishments", "establishment_groups", "establishment_group_links"}
KEPT_TABLES = GIAS_TABLES | {"__EFMigrationsHistory"}
NPD_FOLDERS = {"census", "eyfsp", "ks1", "ks2", "ks4", "mtc", "phonics"}
RANK = {"U": 0, "A": 1, "F": 2}
STEP_TIMEOUT = int(os.environ.get("INGEST_TEST_STEP_TIMEOUT", str(3 * 60 * 60)))


def log(message):
    print(f"[{datetime.now():%H:%M:%S}] {message}", flush=True)


def sh(args, check=True, capture=True, env=None, cwd=None):
    result = subprocess.run(args, capture_output=capture, text=True, env=env, cwd=cwd)
    if check and result.returncode != 0:
        raise SystemExit(f"Command failed ({result.returncode}): {' '.join(map(str, args))}\n{result.stdout or ''}{result.stderr or ''}")
    return result


# --- Postgres, through psql in the container so it doesn't need a local psql -----------------------------------------

def psql(sql, db="giap"):
    out = sh([PODMAN, "exec", "-i", PG_CONTAINER, "psql", "-U", "postgres", "-d", db, "-v", "ON_ERROR_STOP=1",
              "-X", "-q", "-At", "-F", "\t", "-c", sql]).stdout
    return [line.split("\t") for line in out.splitlines() if line]


def q(value):
    return "'" + str(value).replace("'", "''") + "'"


# --- Azurite and Hangfire, through harness.cs, with the test connection strings only --------------------------------

def harness(*args, check=True):
    return sh(["dotnet", "run", "--no-build", str(HARNESS_CS), "--", *args], env=dotnet_env(), check=check)


def enqueue(*args):
    return harness(*args).stdout.strip().splitlines()[-1]


def blob_exists(container, name):
    return harness("exists", container, name).stdout.strip().endswith("true")


def list_blobs(container):
    return sorted(tuple(line.split("\t")) for line in harness("list", container).stdout.splitlines() if line)


# --- Containers -------------------------------------------------------------------------------------------------------

def container_running(name):
    r = sh([PODMAN, "container", "inspect", "--format", "{{.State.Running}}", name], check=False)
    return r.returncode == 0 and r.stdout.strip() == "true"


def start_postgres():
    if not container_running(PG_CONTAINER):
        sh([PODMAN, "rm", "-f", PG_CONTAINER], check=False)
        log(f"Starting {PG_IMAGE} on port {PG_PORT}")
        sh([PODMAN, "run", "-d", "--name", PG_CONTAINER, "-p", f"127.0.0.1:{PG_PORT}:5432",
            "-e", "POSTGRES_PASSWORD=postgres", "-v", f"{PG_VOLUME}:/var/lib/postgresql", PG_IMAGE])
    for _ in range(60):
        if sh([PODMAN, "exec", PG_CONTAINER, "pg_isready", "-U", "postgres"], check=False).returncode == 0:
            break
        time.sleep(1)
    else:
        raise SystemExit("Postgres didn't start")
    if not psql("SELECT 1 FROM pg_database WHERE datname = 'giap'", db="postgres"):
        psql("CREATE DATABASE giap", db="postgres")


def start_azurite():
    # A new container each run, so storage starts empty
    sh([PODMAN, "rm", "-f", AZURITE_CONTAINER], check=False)
    log(f"Starting {AZURITE_IMAGE} on port {AZURITE_PORT}")
    sh([PODMAN, "run", "-d", "--name", AZURITE_CONTAINER, "-p", f"127.0.0.1:{AZURITE_PORT}:10000", AZURITE_IMAGE,
        "azurite-blob", "--blobHost", "0.0.0.0", "--blobPort", "10000", "--location", "/data",
        "--skipApiVersionCheck", "--loose"])
    # The Worker only creates these in the Local environment; Terraform creates them in deployed ones
    for _ in range(30):
        if harness("create-containers", "ingest", "metadata", "downloads", check=False).returncode == 0:
            break
        time.sleep(1)
    else:
        raise SystemExit("Azurite didn't start")


# --- Worker and jobs --------------------------------------------------------------------------------------------------

def dotnet_env():
    env = dict(os.environ)
    env.update({
        # Not Local, so the Worker doesn't load your User Secrets; everything it needs is set here
        "DOTNET_ENVIRONMENT": "IngestTest",
        "ConnectionStrings__GiapDb": PG_CONNECTION,
        "ConnectionStrings__IngestStorage": STORAGE_CONNECTION,
    })
    return {k: v for k, v in env.items() if not k.startswith("AZURE_STORAGE_")}


def build():
    log("Building the Worker and harness.cs")
    sh(["dotnet", "build", str(WORKER_PROJECT), "-nologo", "-v", "q"])
    sh(["dotnet", "build", str(HARNESS_CS), "-nologo", "-v", "q"])


def migrate():
    log("Applying migrations")
    sh(["dotnet", "tool", "restore"], cwd=REPO)
    sh(["dotnet", "dotnet-ef", "database", "update", "--no-build", "--connection", PG_CONNECTION], cwd=CORE_PROJECT)


def reset_data():
    tables = [r[0] for r in psql("SELECT tablename FROM pg_tables WHERE schemaname = 'public'")]
    emptied = sorted(t for t in tables if t not in KEPT_TABLES)
    log(f"Emptying {', '.join(emptied)}; dropping the hangfire schema")
    if emptied:
        psql("TRUNCATE " + ", ".join(f'"{t}"' for t in emptied) + " CASCADE")
    psql("DROP SCHEMA IF EXISTS hangfire CASCADE")


class Worker:
    def __init__(self, log_path):
        self.log_file = open(log_path, "w")
        log(f"Starting the Worker (log: {log_path})")
        self.process = subprocess.Popen(
            ["dotnet", "run", "--project", str(WORKER_PROJECT), "--no-build", "--no-launch-profile"],
            env=dotnet_env(), stdout=self.log_file, stderr=subprocess.STDOUT, start_new_session=True)
        for _ in range(120):
            self.check()
            if psql("SELECT to_regclass('hangfire.server') IS NOT NULL")[0][0] == "t" and \
                    int(psql("SELECT count(*) FROM hangfire.server")[0][0]) >= 2:
                return
            time.sleep(1)
        raise SystemExit("The Worker didn't start; see its log")

    def check(self):
        if self.process.poll() is not None:
            raise SystemExit(f"The Worker exited with {self.process.returncode}; see {self.log_file.name}")

    def stop(self):
        if self.process.poll() is None:
            log("Stopping the Worker")
            os.killpg(self.process.pid, signal.SIGINT)
            try:
                self.process.wait(60)
            except subprocess.TimeoutExpired:
                os.killpg(self.process.pid, signal.SIGKILL)
        self.log_file.close()



def wait_for_job(job_id, worker, timeout):
    deadline = time.time() + timeout
    while time.time() < deadline:
        worker.check()
        state = psql(f"SELECT statename FROM hangfire.job WHERE id = {int(job_id)}")
        if state and state[0][0] in ("Succeeded", "Failed", "Deleted"):
            return state[0][0]
        time.sleep(3)
    raise SystemExit(f"Job {job_id} didn't finish in {timeout}s")


def import_gias_if_needed(worker, force):
    count = int(psql("SELECT count(*) FROM establishments")[0][0])
    if count and not force:
        log(f"Keeping the GIAS data ({count} establishments)")
        return
    log("Importing GIAS from the GIAS API")
    state = wait_for_job(enqueue("import-gias"), worker, 30 * 60)
    if state != "Succeeded":
        raise SystemExit("The GIAS import failed; see the Worker log")


# --- Steps ------------------------------------------------------------------------------------------------------------

def load_manifest(data_dir, folders):
    """Reads the manifest.json the verification tool's anonymise command writes. Each zip is at <data dir>/<target>,
    and they're listed in the order they're to be uploaded."""
    with open(data_dir / "manifest.json") as f:
        files = json.load(f)["files"]
    rows = []
    for n, file in enumerate(files):
        folder, zip_name = file["target"].split("/", 1)
        words = set(re.split(r"[._\-, ]+", zip_name.lower()))
        years = [int(w) for w in words if w.isdigit() and len(w) == 4]
        end_year = (2000 + years[0] % 100 if folder in ("census", "pupil-premium") else years[0]) if len(years) == 1 else None
        maturities = {{"u": "U", "a": "A", "f": "F", "final": "F"}[w] for w in words if w in ("u", "a", "f", "final")}
        local = data_dir / file["target"]
        r = {
            "path": file["target"],
            "folder": folder,
            "zip_name": zip_name,
            "local": local,
            "order": n,
            # The old pipeline failed on the zips taken from raw/ rather than processed/, except pupil premium, whose
            # uploads it only kept in raw/ (as PP_Source_<time>.zip; processed/ has its output CSVs)
            "stage": "failed" if "/raw/" in file["source"] and "/PP_Source_" not in file["source"] else "processed",
            "academic_year": f"{end_year - 1}/{end_year}" if end_year else "",
            "maturity": maturities.pop() if len(maturities) == 1 else "U",
            "term": next((t for t in ("autumn", "spring", "summer") if t in words), ""),
            "size": local.stat().st_size if local.exists() else 0,
            "data_files": count_data_files(local) if local.exists() else 0,
            # Census and pupil premium years are two 2-digit years, e.g. 2526
            "bad_year": folder in ("census", "pupil-premium") and len(years) == 1 and years[0] % 100 != (years[0] // 100 + 1) % 100,
        }
        if not local.exists():
            log(f"!! Missing {local}; skipping it")
        elif not folders or folder in folders:
            rows.append(r)
    return rows


def count_data_files(local):
    """The zip's data files, as the pipeline sees them: not metadata documents or hidden files."""
    with zipfile.ZipFile(local) as z:
        names = [n for n in z.namelist() if not n.endswith("/") and not n.startswith("__MACOSX/")]
    return sum(1 for n in names
               if not Path(n).name.startswith(".") and Path(n).suffix.lower() not in (".xlsx", ".doc", ".docx"))


class State:
    """What has succeeded so far, to work out what the next zip should do."""

    def __init__(self):
        self.succeeded = {}  # path -> manifest row
        self.order = []  # paths in the order they succeeded
        self.npd = {}  # (folder, term, year) -> highest maturity rank
        self.pp = None  # (year, rank)

    def expect(self, r):
        rank = RANK.get(r["maturity"], 0)
        if r["path"] in self.succeeded:
            return "Duplicate", "already processed, so it's moved to error/ without being processed"
        if r["bad_year"]:
            return "Failed", "its year isn't two consecutive years (the old pipeline loaded it under a wrong year)"
        if r["folder"] == "pupil-premium":
            if r["maturity"] == "A":
                return "Failed", "pupil premium A files are refused"
            if self.pp and (r["academic_year"], rank) < self.pp:
                return "Failed", "older than the stored pupil premium data"
        if r["folder"] in NPD_FOLDERS:
            stored = self.npd.get((r["folder"], r["term"], r["academic_year"]))
            if stored is not None and rank < stored:
                return "Failed", "less mature than the stored data (by the zip's name)"
        if r["stage"] == "failed":
            return "Failed?", "the old pipeline failed on it"
        if r["data_files"] > 1:
            return "Failed?", "it has more than one data file (the old pipeline processed only the first)"
        return "Succeeded", ""

    def record(self, r):
        self.succeeded[r["path"]] = r
        self.order = [p for p in self.order if p != r["path"]] + [r["path"]]
        rank = RANK.get(r["maturity"], 0)
        if r["folder"] == "pupil-premium":
            self.pp = max(self.pp or (r["academic_year"], rank), (r["academic_year"], rank))
        if r["folder"] in NPD_FOLDERS:
            key = (r["folder"], r["term"], r["academic_year"])
            self.npd[key] = max(self.npd.get(key, rank), rank)


def file_row(path):
    rows = psql(f"SELECT status, attempts, coalesce(error, '') FROM ingest_files WHERE path = {q(path)}")
    return (rows[0][0], int(rows[0][1]), rows[0][2]) if rows else (None, 0, "")


def run_errors(path, attempt):
    rows = psql(f"SELECT data_file_name, error FROM ingest_runs WHERE file_path = {q(path)} AND attempt = {attempt} "
                f"AND status = 'Failed' ORDER BY started_at")
    return "; ".join(f"{name}: {error}" for name, error in rows)


def wait_for_file(path, before_attempts, worker):
    deadline = time.time() + STEP_TIMEOUT
    while time.time() < deadline:
        worker.check()
        status, attempts, error = file_row(path)
        if status in ("Succeeded", "Failed") and attempts > before_attempts:
            return status, attempts, error
        time.sleep(3)
    raise SystemExit(f"{path} didn't finish in {STEP_TIMEOUT}s")


def upload_step(r, state, worker):
    expected, why = state.expect(r)
    before_status, before_attempts, _ = file_row(r["path"])
    blob = f"{r['folder']}/upload/{r['zip_name']}"
    harness("upload", "ingest", blob, str(r["local"]))
    enqueue("poll")

    if before_status == "Succeeded":
        # Moved to error/ by the poll without being processed
        deadline = time.time() + 300
        while blob_exists("ingest", blob):
            worker.check()
            if time.time() > deadline:
                raise SystemExit(f"{blob} wasn't picked up")
            time.sleep(3)
        return expected, why, "Duplicate", before_attempts, ""

    status, attempts, error = wait_for_file(r["path"], before_attempts, worker)
    return expected, why, status, attempts, "; ".join(e for e in (error, run_errors(r["path"], attempts)) if e)


def replay_step(path, expected, worker):
    _, before_attempts, _ = file_row(path)
    enqueue("replay", path)
    status, attempts, error = wait_for_file(path, before_attempts, worker)
    return status, attempts, "; ".join(e for e in (error, run_errors(path, attempts)) if e)


def plan_replays(state):
    """Replays that shouldn't change any data: the latest zip of each dataset again, and zips that should now be
    refused."""
    replays = []
    position = {p: i for i, p in enumerate(state.order)}
    latest = {}
    for path in state.order:
        r = state.succeeded[path]
        latest[(r["folder"], r["term"])] = path
    last_fe_pp = max((position[p] for p in state.order if state.succeeded[p]["folder"] == "fe_pp"), default=-1)
    for (folder, _), path in sorted(latest.items()):
        # An FE pupil premium file replaces all FE data, so replaying it would remove SEN files loaded after it, and
        # a SEN file loaded before the last FE pupil premium file isn't in the data any more
        if folder == "fe_pp" or (folder == "fe_sen" and position[path] < last_fe_pp):
            continue
        replays.append((path, "Succeeded", "the latest zip again; it should leave the same data"))

    for path in reversed(state.order):
        r = state.succeeded[path]
        rank = RANK.get(r["maturity"], 0)
        if r["folder"] in NPD_FOLDERS and rank < state.npd[(r["folder"], r["term"], r["academic_year"])]:
            if not any(p == path for p, _, _ in replays):
                replays.append((path, "Failed", "a more mature file has been loaded since"))
        if r["folder"] == "pupil-premium" and (r["academic_year"], rank) < state.pp:
            replays.append((path, "Failed", "older than the stored pupil premium data"))
    # One refusal per dataset is enough
    seen, result = set(), []
    for path, expected, why in replays:
        r = state.succeeded[path]
        key = (expected, r["folder"], r["term"])
        if expected == "Failed" and key in seen:
            continue
        seen.add(key)
        result.append((path, expected, why))
    return result


# --- Snapshots of the data, to compare replays and runs ----------------------------------------------------------------

def snapshot_tables():
    """Each table's row count and an order-independent digest of its rows, per dataset and year where it has them.
    created_at is left out, as a replay sets it again."""
    tables = [r[0] for r in psql("SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY tablename")]
    rows = []
    for table in tables:
        if table.startswith("ingest_") or table == "__EFMigrationsHistory":
            continue
        columns = {r[0] for r in psql(f"SELECT column_name FROM information_schema.columns WHERE table_name = {q(table)}")}
        group = [c for c in ("dataset", "academic_year") if c in columns]
        key = " || ' ' || ".join(f"coalesce({c}::text, '')" for c in group) if group else "''"
        digest = "coalesce(sum(('x' || substr(md5((to_jsonb(t) - 'created_at')::text), 1, 15))::bit(60)::bigint::numeric), 0)"
        sql = f"SELECT {key}, count(*), {digest} FROM \"{table}\" t"
        if group:
            sql += " GROUP BY " + ", ".join(group) + " ORDER BY " + ", ".join(group)
        for part, count, total in psql(sql):
            rows.append((table, part, count, f"{int(total):x}"))
    return rows


def snapshot_blobs():
    return {c: list_blobs(c) for c in ("downloads", "metadata")}


def diff_lines(before, after):
    b, a = set(map(tuple, before)), set(map(tuple, after))
    return [("-",) + x for x in sorted(b - a)] + [("+",) + x for x in sorted(a - b)]


# --- Reports ----------------------------------------------------------------------------------------------------------

def write_tsv(path, header, rows):
    with open(path, "w", newline="") as f:
        w = csv.writer(f, delimiter="\t", lineterminator="\n")
        w.writerow(header)
        w.writerows(rows)


def read_tsv(path):
    if not path.exists():
        return None
    with open(path, newline="") as f:
        return [tuple(r) for r in csv.reader(f, delimiter="\t")][1:]


def write_reports(out, steps, tables, blobs):
    write_tsv(out / "steps.tsv",
              ["n", "phase", "path", "expected", "why", "actual", "ok", "attempt", "seconds", "error"], steps)
    write_tsv(out / "runs.tsv",
              ["path", "attempt", "data_file", "dataset", "academic_year", "version", "read", "written", "removed",
               "rejected", "status", "seconds", "error"],
              psql("SELECT file_path, attempt, data_file_name, coalesce(dataset, ''), coalesce(academic_year, ''), "
                   "coalesce(ingest_version::text, ''), coalesce(records_read::text, ''), "
                   "coalesce(records_written::text, ''), coalesce(records_removed::text, ''), "
                   "coalesce(records_rejected::text, ''), status, "
                   "coalesce(round(extract(epoch FROM finished_at - started_at))::text, ''), "
                   "coalesce(replace(replace(error, E'\\t', ' '), E'\\n', ' '), '') "
                   "FROM ingest_runs ORDER BY started_at"))
    # Reasons only, not the rows' data
    write_tsv(out / "rejections.tsv", ["path", "data_file", "reason", "rows"],
              psql("SELECT r.file_path, r.data_file_name, reason, count(*) FROM ingest_rejected_rows x "
                   "JOIN ingest_runs r ON r.id = x.run_id, unnest(x.reasons) reason "
                   "GROUP BY 1, 2, 3 ORDER BY 1, 2, 4 DESC"))
    write_tsv(out / "tables.tsv", ["table", "partition", "rows", "digest"], tables)
    write_tsv(out / "downloads.tsv", ["name", "size", "md5"], blobs["downloads"])
    write_tsv(out / "metadata.tsv", ["name", "size", "md5"], blobs["metadata"])


def compare(previous, out):
    """What changed since the previous run, ignoring timings."""
    lines = [f"Compared with {previous.name}", ""]

    def section(title, before, after):
        if before is None:
            return
        changes = diff_lines(before, after)
        lines.append(f"## {title}: {'no change' if not changes else f'{len(changes)} lines differ'}")
        lines.extend("  " + " ".join(map(str, c)) for c in changes[:200])
        if len(changes) > 200:
            lines.append(f"  ... and {len(changes) - 200} more")
        lines.append("")

    def steps(path):
        rows = read_tsv(path)
        return None if rows is None else [(r[2], r[1], r[5], r[6]) for r in rows]

    def runs(path):
        rows = read_tsv(path)
        return None if rows is None else [r[:11] for r in rows]

    section("Step outcomes (path, phase, actual, ok)", steps(previous / "steps.tsv"), steps(out / "steps.tsv"))
    section("Runs (without timings and errors)", runs(previous / "runs.tsv"), runs(out / "runs.tsv"))
    section("Rejections", read_tsv(previous / "rejections.tsv"), read_tsv(out / "rejections.tsv"))
    section("Tables", read_tsv(previous / "tables.tsv"), read_tsv(out / "tables.tsv"))

    before, after = read_tsv(previous / "downloads.tsv"), read_tsv(out / "downloads.tsv")
    if before is not None:
        b, a = {r[0]: r for r in before}, {r[0]: r for r in after}
        changed = [n for n in a if n in b and a[n] != b[n]]
        lines.append(f"## Prepared downloads: {len(a)} files; {len(set(a) - set(b))} new, "
                     f"{len(set(b) - set(a))} gone, {len(changed)} changed")
        for title, names in (("new", sorted(set(a) - set(b))), ("gone", sorted(set(b) - set(a))), ("changed", sorted(changed))):
            lines.extend(f"  {title} {n}" for n in names[:50])
        lines.append("")
    (out / "compare.md").write_text("\n".join(lines))
    return lines


# --- Commands ---------------------------------------------------------------------------------------------------------

def run(args):
    data_dir = Path(args.data_dir).resolve()
    folders = set(args.folders.split(",")) if args.folders else set()
    rows = load_manifest(data_dir, folders)
    if not rows:
        raise SystemExit("Nothing to run")

    commit = sh(["git", "-C", str(REPO), "rev-parse", "--short", "HEAD"]).stdout.strip()
    dirty = sh(["git", "-C", str(REPO), "status", "--porcelain", "--untracked-files=no"]).stdout.strip()
    results = data_dir / "results"
    # Runs that finished; one that was stopped part way has no summary
    previous = sorted(p.parent for p in results.glob("*/summary.md")) if results.exists() else []
    out = results / f"{datetime.now():%Y%m%d-%H%M%S}-{commit}{'-dirty' if dirty else ''}"
    out.mkdir(parents=True)

    # A full run takes hours; a Mac that sleeps part way through makes every step after it take far longer
    if shutil.which("caffeinate"):
        subprocess.Popen(["caffeinate", "-i", "-s", "-w", str(os.getpid())])

    build()
    start_postgres()
    migrate()
    reset_data()
    start_azurite()
    worker = Worker(out / "worker.log")
    steps, failures = [], []
    started = time.time()
    try:
        import_gias_if_needed(worker, args.reimport_gias)
        state = State()

        for n, r in enumerate(rows, 1):
            log(f"[{n}/{len(rows)}] Uploading {r['path']} ({int(r['size']) / 1024 ** 2:.0f} MiB)")
            t = time.time()
            expected, why, actual, attempt, error = upload_step(r, state, worker)
            ok = actual == expected or (expected == "Failed?" and actual == "Failed")
            ok_text = "yes" if ok else ("check" if expected == "Failed?" else "NO")
            if actual == "Succeeded":
                state.record(r)
            steps.append((n, "history", r["path"], expected, why, actual, ok_text, attempt, round(time.time() - t), error))
            log(f"    {actual}{'' if ok else f' (expected {expected}: {why})'} in {round(time.time() - t)}s"
                f"{': ' + error[:300] if error else ''}")
            if ok_text == "NO":
                failures.append(f"{r['path']}: {actual}, expected {expected} ({why}) {error[:300]}")

        replay_changes = []
        if not args.no_replays:
            replays = plan_replays(state)
            log(f"Snapshotting the data before {len(replays)} replays")
            tables_before, blobs_before = snapshot_tables(), snapshot_blobs()
            for path, expected, why in replays:
                n = len(steps) + 1
                log(f"[{n}] Replaying {path} (expect {expected}: {why})")
                t = time.time()
                actual, attempt, error = replay_step(path, expected, worker)
                ok = actual == expected
                steps.append((n, "replay", path, expected, why, actual, "yes" if ok else "NO", attempt,
                              round(time.time() - t), error))
                log(f"    {actual} in {round(time.time() - t)}s{': ' + error[:300] if error else ''}")
                if not ok:
                    failures.append(f"replay {path}: {actual}, expected {expected} ({why}) {error[:300]}")
            log("Checking the replays left the data as it was")
            tables, blobs = snapshot_tables(), snapshot_blobs()
            replay_changes = [("table",) + c for c in diff_lines(tables_before, tables)]
            for container in blobs:
                replay_changes += [(container,) + c for c in diff_lines(blobs_before[container], blobs[container])]
            if replay_changes:
                failures.append(f"the replays changed data: {len(replay_changes)} lines differ (see replay-changes.tsv)")
            write_tsv(out / "replay-changes.tsv", ["what", "change", "name", "partition/size", "rows/md5", "digest"],
                      replay_changes)
        else:
            tables, blobs = snapshot_tables(), snapshot_blobs()

        write_reports(out, steps, tables, blobs)
    finally:
        worker.stop()

    summary = [
        f"# Ingest test run {out.name}",
        "",
        f"{len(steps)} steps in {round((time.time() - started) / 60)} minutes; "
        f"{sum(1 for s in steps if s[6] == 'yes')} as expected, {sum(1 for s in steps if s[6] == 'check')} to check, "
        f"{sum(1 for s in steps if s[6] == 'NO')} not as expected.",
        "",
    ]
    if failures:
        summary += ["## Not as expected", ""] + [f"- {f}" for f in failures] + [""]
    checks = [s for s in steps if s[6] == "check"]
    if checks:
        summary += ["## To check: the old pipeline failed on these, the new one didn't", ""]
        summary += [f"- {s[2]}: {s[5]}" for s in checks] + [""]
    summary += ["Files: steps.tsv, runs.tsv, rejections.tsv, tables.tsv, downloads.tsv, metadata.tsv, "
                "replay-changes.tsv, worker.log"]
    if previous:
        summary += ["", "Changes since the previous run are in compare.md."]
    (out / "summary.md").write_text("\n".join(summary) + "\n")
    print("\n" + "\n".join(summary))
    if previous:
        print("\n" + "\n".join(compare(previous[-1], out)[:60]))
    print(f"\nResults: {out}")
    sys.exit(1 if failures else 0)


def down(_):
    sh([PODMAN, "rm", "-f", PG_CONTAINER, AZURITE_CONTAINER], check=False)
    log("Stopped the test containers; the database volume is kept")


def purge(_):
    down(_)
    sh([PODMAN, "volume", "rm", "-f", PG_VOLUME], check=False)
    log(f"Removed {PG_VOLUME}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    p = sub.add_parser("run", help="run the pipeline over the downloaded zips")
    p.add_argument("data_dir", help="the anonymised files: manifest.json and the zips at their targets")
    p.add_argument("--folders", help="only these new-pipeline folders, comma-separated, e.g. census,ks2")
    p.add_argument("--no-replays", action="store_true", help="skip the replay checks")
    p.add_argument("--reimport-gias", action="store_true", help="import GIAS again")
    p.set_defaults(func=run)
    sub.add_parser("down", help="stop the test containers").set_defaults(func=down)
    sub.add_parser("purge", help="remove the test containers and database").set_defaults(func=purge)
    args = parser.parse_args()
    args.func(args)


if __name__ == "__main__":
    main()
