"""Chooses a set of zips from the old pipeline's history that exercises every path through the new pipeline.

Reads the inventory written by inventory.sh and writes selection.tsv, which download.sh reads. Run it with:

    python3 -I select_files.py inventory.tsv > selection.tsv

It prints a summary of everything in the history, and why each zip was chosen, to stderr.

The old pipeline copies every upload to <folder>/raw/<zip>_<yyyyMMddHHmmss> and every upload it processed to
<folder>/processed/<zip>_processed_<yyyyMMddHHmmss>. A raw copy with no processed copy shortly after it is an upload
the old pipeline failed on.
"""

from __future__ import annotations

import csv
import re
import sys
from collections import defaultdict
from dataclasses import dataclass
from datetime import datetime, timedelta

# Old pipeline folder -> new pipeline folder
FOLDERS = {
    "census": "census",
    "eyfsp": "eyfsp",
    "ks1": "ks1",
    "ks2": "ks2",
    "ks4": "ks4",
    "mtc": "mtc",
    "phonics": "phonics",
    "pupil-premium": "pupil-premium",
    "fe_pp": "fe_pp",
    "fe_sen": "fe_sen",
    "cla/ks2": "cla-ks2",
    "cla/ks4": "cla-ks4",
}

NPD_FOLDERS = {"census", "eyfsp", "ks1", "ks2", "ks4", "mtc", "phonics"}

# Folders whose names have an academic year like 2425 rather than the year it ends in
TWO_YEAR_FOLDERS = {"census", "pupil-premium"}

MATURITIES = {"u": "U", "a": "A", "f": "F", "final": "F"}
CENSUS_TERMS = ("autumn", "spring", "summer")
MATURITY_ORDER = {"U": 0, "A": 1, "F": 2}

# How long after a raw copy its processed copy can be written and still count as the same upload
PROCESSED_WINDOW = timedelta(hours=24)

# How many failed uploads to take from each folder
FAILED_PER_FOLDER = 2

BLOB_PATTERN = re.compile(
    r"^(?P<folder>" + "|".join(re.escape(f) for f in sorted(FOLDERS, key=len, reverse=True)) + r")/"
    r"(?P<stage>raw|processed)/(?P<zip>[^/]+?\.zip)(?:_processed)?_(?P<ts>\d{14})$",
    re.IGNORECASE,
)


@dataclass
class Upload:
    blob: str
    folder: str
    stage: str
    zip_name: str
    copied_at: datetime
    size: int
    term: str | None
    end_year: int | None
    maturity: str


def parse(row):
    m = BLOB_PATTERN.match(row["name"])
    if not m:
        return None
    folder = m["folder"].lower()
    zip_name = m["zip"]
    words = set(re.split(r"[._\-, ]+", zip_name.lower()))

    end_year = None
    years = [w for w in words if w.isdigit() and len(w) == 4]
    if len(years) == 1:
        y = int(years[0])
        end_year = 2000 + y % 100 if folder in TWO_YEAR_FOLDERS else y

    maturities = {MATURITIES[w] for w in words if w in MATURITIES}
    maturity = maturities.pop() if len(maturities) == 1 else ("U" if not maturities else "?")

    terms = [t for t in CENSUS_TERMS if t in words]
    term = terms[0] if len(terms) == 1 else None

    return Upload(
        blob=row["name"],
        folder=folder,
        stage=m["stage"].lower(),
        zip_name=zip_name,
        copied_at=datetime.strptime(m["ts"], "%Y%m%d%H%M%S"),
        size=int(row["size"] or 0),
        term=term,
        end_year=end_year,
        maturity=maturity,
    )


def academic_year(u):
    return f"{u.end_year - 1}/{u.end_year}" if u.end_year else "?"


def main(path):
    with open(path, newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t"))

    uploads, ignored = [], defaultdict(int)
    for row in rows:
        u = parse(row)
        if u:
            uploads.append(u)
        else:
            top = "/".join(row["name"].split("/")[:2])
            ignored[top] += 1

    processed = [u for u in uploads if u.stage == "processed"]
    raw = [u for u in uploads if u.stage == "raw"]

    # A raw copy is a failed upload if no processed copy of the same zip follows it
    processed_by_zip = defaultdict(list)
    for p in processed:
        processed_by_zip[(p.folder, p.zip_name)].append(p.copied_at)
    failed = [
        r for r in raw
        if not any(r.copied_at <= t <= r.copied_at + PROCESSED_WINDOW for t in processed_by_zip[(r.folder, r.zip_name)])
    ]

    chosen = {}  # blob -> (upload, reason)

    def choose(u, reason):
        if u.blob not in chosen:
            chosen[u.blob] = (u, reason)

    def latest(items):
        return max(items, key=lambda u: u.copied_at)

    by_folder = defaultdict(list)
    for p in processed:
        by_folder[p.folder].append(p)

    for folder, items in sorted(by_folder.items()):
        # Census zips are per term; treat each term as its own dataset
        groups = defaultdict(list)
        for u in items:
            groups[u.term if folder == "census" else None].append(u)

        for term, group in sorted(groups.items(), key=lambda g: g[0] or ""):
            label = f"{folder}{' ' + term if term else ''}"
            years = sorted({u.end_year for u in group if u.end_year}, reverse=True)

            if folder in NPD_FOLDERS:
                # The two latest years, every maturity in each: multiple years per pupil, and U -> A -> F
                for year in years[:2]:
                    for mat in sorted({u.maturity for u in group if u.end_year == year}, key=lambda m: MATURITY_ORDER.get(m, 9)):
                        choose(latest([u for u in group if u.end_year == year and u.maturity == mat]),
                               f"{label} {year - 1}/{year}: {mat}, latest academic years")
                # A year with more than one maturity, if the latest two have none, for the maturity rule
                if not any(len({u.maturity for u in group if u.end_year == y}) > 1 for y in years[:2]):
                    for year in years[2:]:
                        mats = {u.maturity for u in group if u.end_year == year}
                        if len(mats) > 1:
                            for mat in mats:
                                choose(latest([u for u in group if u.end_year == year and u.maturity == mat]),
                                       f"{label} {year - 1}/{year}: {mat}, a year with more than one maturity")
                            break

            elif folder == "pupil-premium":
                if years:
                    for mat in ("U", "F"):
                        cands = [u for u in group if u.end_year == years[0] and u.maturity == mat]
                        if cands:
                            choose(latest(cands), f"{label} {years[0] - 1}/{years[0]}: {mat}, the current data")
                if len(years) > 1:
                    choose(latest([u for u in group if u.end_year == years[1]]),
                           f"{label} {years[1] - 1}/{years[1]}: older file, should fail against newer stored data")
                amended = [u for u in group if u.maturity == "A"]
                if amended:
                    choose(latest(amended), f"{label}: A file, should be refused")

            elif folder == "fe_pp":
                for year in years[:2]:
                    choose(latest([u for u in group if u.end_year == year]),
                           f"{label} {year - 1}/{year}: replaces all FE data")

            elif folder == "fe_sen":
                for year in years[:2]:
                    choose(latest([u for u in group if u.end_year == year]),
                           f"{label} {year - 1}/{year}: SEN records for a year")

            else:  # cla/ks2, cla/ks4
                if group:
                    choose(latest(group), f"{label}: latest")

            # The same zip processed more than once, e.g. a re-upload after a fix
            dup_counts = defaultdict(list)
            for u in group:
                dup_counts[u.zip_name].append(u)
            redone = [v for v in dup_counts.values() if len(v) > 1]
            if redone:
                latest_redone = max(redone, key=lambda v: latest(v).copied_at)
                for u in sorted(latest_redone, key=lambda u: u.copied_at)[-2:]:
                    choose(u, f"{label}: same zip processed more than once")

    failed_by_folder = defaultdict(list)
    for r in failed:
        failed_by_folder[r.folder].append(r)
    for folder, items in sorted(failed_by_folder.items()):
        for u in sorted(items, key=lambda u: u.copied_at, reverse=True)[:FAILED_PER_FOLDER]:
            choose(u, f"{folder}: failed in the old pipeline (no processed copy)")

    print_summary(processed, failed, ignored, chosen)

    w = csv.writer(sys.stdout, delimiter="\t", lineterminator="\n")
    w.writerow(["blob", "size", "folder", "zip_name", "academic_year", "maturity", "copied_at", "stage", "reason"])
    for u, reason in sorted(chosen.values(), key=lambda c: (c[0].folder, c[0].copied_at)):
        w.writerow([u.blob, u.size, FOLDERS[u.folder], u.zip_name, academic_year(u), u.maturity,
                    u.copied_at.isoformat(), "failed" if u.stage == "raw" else "processed", reason])


def print_summary(processed, failed, ignored, chosen):
    err = sys.stderr
    print("== Processed uploads in the history (folder, term, academic year, maturity: count)", file=err)
    counts = defaultdict(int)
    for u in processed:
        counts[(u.folder, u.term or "", academic_year(u), u.maturity)] += 1
    for k, v in sorted(counts.items()):
        print(f"  {k[0]:<14}{k[1]:<8}{k[2]:<11}{k[3]}  {v}", file=err)

    print(f"\n== Failed uploads (raw with no processed copy): {len(failed)}", file=err)
    fc = defaultdict(int)
    for u in failed:
        fc[u.folder] += 1
    for k, v in sorted(fc.items()):
        print(f"  {k:<14}{v}", file=err)

    unparsed = [u for u in processed if u.end_year is None or u.maturity == "?"]
    if unparsed:
        print("\n== Zip names whose year or maturity couldn't be read (check these)", file=err)
        for u in sorted({u.blob for u in unparsed}):
            print(f"  {u}", file=err)

    print("\n== Blobs ignored (not raw/processed zips of a dataset folder), by top folders", file=err)
    for k, v in sorted(ignored.items()):
        print(f"  {k:<40}{v}", file=err)

    total = sum(u.size for u, _ in chosen.values())
    print(f"\n== Selected {len(chosen)} zips, {total / 1024 ** 3:.2f} GiB", file=err)
    for u, reason in sorted(chosen.values(), key=lambda c: (c[0].folder, c[0].copied_at)):
        print(f"  {u.size / 1024 ** 2:>9.1f} MiB  {u.blob}\n               {reason}", file=err)

    missing = sorted(set(FOLDERS) - {u.folder for u, _ in chosen.values()})
    if missing:
        print(f"\n!! No uploads found for: {', '.join(missing)}", file=err)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
