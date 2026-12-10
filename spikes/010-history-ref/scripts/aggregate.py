# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Spec 010 spike, phase 2: turn job logs into results/<provider>.json.
# Reads MEASURE {json} lines (measure.sh) and "RESULT F4 ..." lines (hr.sh f4)
# from the given log files. Percentiles are nearest-rank: p95 of 20 samples is
# the 19th smallest. Throwaway; not shipped.
#
# Usage: python3 -I aggregate.py <provider> <meta.json> <out.json> <log>...

import json
import math
import re
import sys
from collections import defaultdict

NUMERIC = ("ms", "bytes", "bloblessMs", "bloblessBytes", "treeMs", "stateMs", "stateBytes",
           "batchMs", "batchBytes", "packBytes", "gitKb", "gitKbBefore", "gitKbAfter", "dropMs",
           "shardBytes", "runBytes", "fetches", "objects", "blobs", "trees", "commits", "tries",
           "hiddenPending")


def rank(values, p):
    ordered = sorted(values)
    return ordered[max(0, math.ceil(p / 100 * len(ordered)) - 1)]


def stats(values):
    return {"n": len(values), "min": min(values), "p50": rank(values, 50), "p95": rank(values, 95),
            "max": max(values)}


def main():
    provider, meta_path, out_path, logs = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4:]
    with open(meta_path, encoding="utf-8") as f:
        meta = json.load(f)
    samples = defaultdict(list)
    f4 = []
    f4_line = re.compile(r"RESULT F4 (\S+) (.*?)(?: ms=(\d+))?$")
    for path in logs:
        with open(path, encoding="utf-8", errors="replace") as f:
            for line in f:
                # Provider logs prefix lines with timestamps; take what follows the marker.
                at = line.find("MEASURE {")
                if at >= 0:
                    try:
                        sample = json.loads(line[at + len("MEASURE "):].strip())
                    except json.JSONDecodeError:
                        continue
                    samples[(sample["id"], sample["variant"])].append(sample)
                    continue
                at = line.find("RESULT F4 ")
                if at >= 0:
                    m = f4_line.match(line[at:].strip())
                    if m:
                        tries = re.search(r"tries=(\d+)", m.group(2))
                        f4.append({"outcome": m.group(1), "detail": m.group(2).strip(),
                                   "tries": int(tries.group(1)) if tries else None,
                                   "ms": int(m.group(3)) if m.group(3) else None})

    measures = {}
    for (mid, variant), rows in sorted(samples.items()):
        entry = {"samples": len(rows)}
        for key in NUMERIC:
            values = [r[key] for r in rows if isinstance(r.get(key), int)]
            if values:
                entry[key] = stats(values)
        flags = defaultdict(lambda: defaultdict(int))
        for r in rows:
            for k, v in r.items():
                if k in ("job", "id", "variant", "error") or k in NUMERIC:
                    continue
                flags[k][str(v)] += 1
        if flags:
            entry["values"] = {k: dict(v) for k, v in flags.items()}
        errors = sorted({r["error"] for r in rows if r.get("error")})
        if errors:
            entry["errors"] = errors[:5]
        measures[f"{mid}.{variant}"] = entry

    if f4:
        landed = [r for r in f4 if r["outcome"] in ("appended", "created")]
        measures["F4.append"] = {
            "samples": len(f4),
            "landed": len(landed),
            "outcomes": {o: sum(1 for r in f4 if r["outcome"] == o) for o in sorted({r["outcome"] for r in f4})},
            "tries": stats([r["tries"] for r in landed if r["tries"] is not None]) if landed else None,
            "triesHistogram": {str(t): sum(1 for r in landed if r["tries"] == t)
                               for t in sorted({r["tries"] for r in landed if r["tries"] is not None})},
            "ms": stats([r["ms"] for r in f4 if r["ms"] is not None]) if any(r["ms"] for r in f4) else None,
            "refused": sorted({r["detail"] for r in f4 if r["outcome"] not in ("appended", "created")})[:5],
        }

    result = {"provider": provider, **meta, "percentiles": "nearest rank", "measures": measures,
              "raw": {f"{k[0]}.{k[1]}": v for k, v in sorted(samples.items())}, "rawF4": f4}
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(result, f, indent=2, sort_keys=False)
        f.write("\n")


if __name__ == "__main__":
    main()
