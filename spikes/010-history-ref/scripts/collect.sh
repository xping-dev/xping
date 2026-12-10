#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# FU-006-0001: download one measure run's job logs into /Users/adrian/Dev/xping/fu006-history/logs/<provider>/.
# Usage: collect.sh <github|gitlab|azure> <run, pipeline or build id>
set -euo pipefail
provider=${1:?github, gitlab or azure} id=${2:?run id}
name=xping-history-spike
out=/Users/adrian/Dev/xping/fu006-history/logs/$provider
rm -rf "$out"; mkdir -p "$out"

case "$provider" in
  github)
    env -u GITHUB_TOKEN -u GH_TOKEN gh run view "$id" -R "xping-admin/$name" --log >"$out/run.log"
    ;;
  gitlab)
    p="projects/xping-admin%2F$name"
    for job in $(glab api "$p/pipelines/$id/jobs?per_page=100" | python3 -I -c 'import json,sys; [print(j["id"]) for j in json.load(sys.stdin)]'); do
      glab api "$p/jobs/$job/trace" >"$out/$job.log"
    done
    ;;
  azure)
    token=$(az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv)
    api="https://dev.azure.com/xping-dev/$name/_apis/build/builds/$id"
    get() { curl -sSf -H @<(printf 'Authorization: Bearer %s' "$token") -H "Accept: $2" "$1"; }
    # Only the measure steps' logs: the job logs repeat them and would count each sample twice.
    for log in $(get "$api/timeline?api-version=7.1" application/json | python3 -I -c '
import json, sys
for r in json.load(sys.stdin)["records"]:
    if r["type"] == "Task" and r["name"].startswith("measure") and r.get("log"):
        print(r["log"]["id"])'); do
      get "$api/logs/$log?api-version=7.1" text/plain >"$out/$log.log"
    done
    ;;
  *) echo "unknown provider" >&2; exit 64 ;;
esac

count() { cat "$out"/* | grep -cF "\"id\":\"M4\",\"variant\":\"$1\"" || true; }
echo "$provider: check reads in the 20 jobs: $(count sequence) (want 20), alone: $(count sequence-alone) (want 20)"
