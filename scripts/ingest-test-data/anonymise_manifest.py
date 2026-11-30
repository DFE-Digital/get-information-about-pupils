"""Turns the zips chosen by select_files.py into a manifest for the verification tool's anonymise command.

    python3 -I anonymise_manifest.py selection.tsv > manifest.json

The zips are listed in the order the old pipeline processed them. The anonymise command needs each target (ingest
file path) to be unique, so where two chosen zips have the same name, only one is kept: the one the old pipeline
processed, or the later one if both were. What's left out is listed on stderr.
"""

import csv
import json
import sys


def main(path):
    with open(path, newline="") as f:
        rows = sorted(csv.DictReader(f, delimiter="\t"), key=lambda r: r["copied_at"])

    by_target = {}
    for r in rows:
        target = f"{r['folder']}/{r['zip_name']}"
        kept = by_target.get(target)
        # Prefer a processed copy to a failed one, then the later one
        if kept is None or (r["stage"], r["copied_at"]) >= (kept["stage"], kept["copied_at"]) or kept["stage"] == "failed":
            if kept is not None:
                print(f"Left out {kept['blob']} ({kept['reason']}): {target} is also {r['blob']}", file=sys.stderr)
            by_target[target] = r
        else:
            print(f"Left out {r['blob']} ({r['reason']}): {target} is also {kept['blob']}", file=sys.stderr)

    files = [{"source": r["blob"], "target": f"{r['folder']}/{r['zip_name']}"}
             for r in sorted(by_target.values(), key=lambda r: r["copied_at"])]
    json.dump({"files": files}, sys.stdout, indent=4)
    print()


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
