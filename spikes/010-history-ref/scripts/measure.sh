#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Spec 010 spike, phase 2: one iteration of the read-path and size measures
# (§8 F1-F3, §9.2 M1-M5) against the generated history. Throwaway; not shipped.
#
# Usage: measure.sh <all|checkout|m4|split> [checkout-dir]
#   split: what the batch costs by part (shards alone, runs alone) and one blob:limit fetch
#   m4: only check's read sequence, M_REPEAT times in a row (no other load in the job)
#
# Environment (the secret only ever arrives through the environment):
#   HR_URL, HR_REF, HR_AUTH, HR_USER, HR_SECRET   as hr.sh
#   HR_DEFAULT    the default branch, default main
#   M_JOB         label of this job (matrix index)
#   M_EXTRA       1: also the one-off checks (M2 in an existing clone, M3's
#                 split, F3's lazy fetch)
#   M_VARIANT     the CI checkout variant of this job (F5)
#
# Prints one line per measure: MEASURE {json}. Never prints a credential.

set -uo pipefail

HR_REF=${HR_REF:-xping-history}
HR_DEFAULT=${HR_DEFAULT:-main}
M_JOB=${M_JOB:-0}

export LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_ASKPASS=
unset GIT_CONFIG_PARAMETERS GIT_TRACE GIT_CURL_VERBOSE GIT_TRACE_CURL GIT_TRACE_PACKET

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

mask() {
  if [ -n "${GITHUB_ACTIONS:-}" ]; then echo "::add-mask::$1"; fi
  if [ -n "${TF_BUILD:-}" ]; then echo "##vso[task.setvariable variable=m_mask_$RANDOM;issecret=true]$1"; fi
}

cfg_n=0
cfg() {
  export "GIT_CONFIG_KEY_$cfg_n=$1" "GIT_CONFIG_VALUE_$cfg_n=$2"
  cfg_n=$((cfg_n + 1))
}

case "${HR_AUTH:-none}" in
  basic)
    header=$(printf '%s:%s' "${HR_USER:-x-access-token}" "${HR_SECRET:?}" | base64 | tr -d '\n')
    mask "$header"
    cfg "http.$HR_URL.extraHeader" ""
    cfg "http.$HR_URL.extraHeader" "Authorization: Basic $header"
    ;;
  bearer)
    mask "$HR_SECRET"
    cfg "http.$HR_URL.extraHeader" ""
    cfg "http.$HR_URL.extraHeader" "Authorization: Bearer ${HR_SECRET:?}"
    ;;
  none) ;;
  *) echo "unknown HR_AUTH" >&2; exit 64 ;;
esac
cfg credential.helper ""
# Keep every received pack as a pack, so its size is the bytes received.
cfg fetch.unpackLimit 1
cfg transfer.unpackLimit 1
cfg gc.auto 0
cfg maintenance.auto false
cfg advice.detachedHead false
export GIT_CONFIG_COUNT=$cfg_n

if [[ $(date +%s%3N) =~ ^[0-9]+$ ]]; then
  now_ms() { date +%s%3N; }
else
  now_ms() { perl -MTime::HiRes=time -e 'printf "%d\n", time * 1000'; }
fi

pack_bytes() { # git dir → bytes in its packs
  local total=0 f
  for f in "$1"/objects/pack/*.pack; do
    [ -e "$f" ] && total=$((total + $(wc -c <"$f")))
  done
  echo "$total"
}

dir_kb() { du -sk "$1" | cut -f1; }

# MEASURE line: id, variant, then key=value pairs (numbers or true/false as is, the rest quoted).
emit() {
  local id=$1 variant=$2 kv out
  shift 2
  out="{\"job\":\"$M_JOB\",\"id\":\"$id\",\"variant\":\"$variant\""
  for kv in "$@"; do
    local k=${kv%%=*} v=${kv#*=}
    if [[ $v =~ ^-?[0-9]+$ || $v == true || $v == false ]]; then
      out="$out,\"$k\":$v"
    else
      v=$(printf '%s' "$v" | sed -E 's#://[^/@ ]+@#://***@#g; s/["\\]/ /g' | tr -d '\n' | cut -c1-200)
      out="$out,\"$k\":\"$v\""
    fi
  done
  printf 'MEASURE %s}\n' "$out"
}

err() { grep -E 'error|fatal|rejected|denied|warning' "$1" | head -n 2 | tr '\n' ' '; }

bare() { # dir [promisor]
  git init -q --bare "$1"
  if [ "${2:-}" = promisor ]; then
    git -C "$1" config core.repositoryformatversion 1
    git -C "$1" config extensions.partialclone origin
    git -C "$1" remote add origin "$HR_URL"
    git -C "$1" config remote.origin.promisor true
    git -C "$1" config remote.origin.partialclonefilter blob:none
  fi
}

has_ref() { git -C "$1" rev-parse -q --verify "$2" >/dev/null && echo true || echo false; }

fetch_flags=(--no-tags --no-write-fetch-head --recurse-submodules=no)

# F5: what the CI's own checkout downloaded.
checkout() {
  local dir=${1:-.} gd
  gd=$(git -C "$dir" rev-parse --absolute-git-dir)
  emit F5 "${M_VARIANT:-default}" \
    "historyRef=$(git -C "$dir" for-each-ref --format=x "refs/remotes/origin/$HR_REF" | grep -q x && echo true || echo false)" \
    "shallow=$(git -C "$dir" rev-parse --is-shallow-repository)" \
    "refs=$(git -C "$dir" for-each-ref refs/remotes | wc -l | tr -d ' ')" \
    "fetchRefspecs=$(git -C "$dir" config --get-all remote.origin.fetch | tr '\n' ' ')" \
    "packBytes=$(pack_bytes "$gd")" \
    "gitKb=$(dir_kb "$gd")"
}

m1() {
  local t ok
  # Full developer clone: every branch, the history one included.
  t=$(now_ms)
  if git clone -q "$HR_URL" "$work/m1" 2>"$work/e"; then ok=true; else ok=false; fi
  emit M1 full "ok=$ok" "ms=$(( $(now_ms) - t ))" "bytes=$(pack_bytes "$work/m1/.git")" \
    "historyRef=$(has_ref "$work/m1" "refs/remotes/origin/$HR_REF")" "error=$(err "$work/e")"

  # Baseline: the same clone without the history branch.
  t=$(now_ms)
  if git clone -q --single-branch --branch "$HR_DEFAULT" "$HR_URL" "$work/m1base" 2>"$work/e"; then ok=true; else ok=false; fi
  emit M1 base "ok=$ok" "ms=$(( $(now_ms) - t ))" "bytes=$(pack_bytes "$work/m1base/.git")" "error=$(err "$work/e")"
  rm -rf "$work/m1base"

  # M2 at clone time: the negative refspec, and the default one must still apply.
  t=$(now_ms)
  if git clone -q -c "remote.origin.fetch=^refs/heads/$HR_REF" "$HR_URL" "$work/m2" 2>"$work/e"; then ok=true; else ok=false; fi
  local ms=$(( $(now_ms) - t )) bytes
  bytes=$(pack_bytes "$work/m2/.git")
  git -C "$work/m2" fetch -q 2>>"$work/e"
  emit M2 clone "ok=$ok" "ms=$ms" "bytes=$bytes" \
    "historyRef=$(has_ref "$work/m2" "refs/remotes/origin/$HR_REF")" \
    "defaultRef=$(has_ref "$work/m2" "refs/remotes/origin/$HR_DEFAULT")" \
    "fetchRefspecs=$(git -C "$work/m2" config --get-all remote.origin.fetch | tr '\n' ' ')" \
    "bytesAfterFetch=$(pack_bytes "$work/m2/.git")" \
    "historyRefAfterFetch=$(has_ref "$work/m2" "refs/remotes/origin/$HR_REF")" "error=$(err "$work/e")"
  rm -rf "$work/m2"

  # M2 without clone: init, the refspec, fetch, checkout.
  t=$(now_ms)
  ok=true
  { git init -q "$work/m2i" &&
    git -C "$work/m2i" remote add origin "$HR_URL" &&
    git -C "$work/m2i" config --add remote.origin.fetch "^refs/heads/$HR_REF" &&
    git -C "$work/m2i" fetch -q origin &&
    git -C "$work/m2i" checkout -q -b "$HR_DEFAULT" "origin/$HR_DEFAULT"; } 2>"$work/e" || ok=false
  emit M2 init "ok=$ok" "ms=$(( $(now_ms) - t ))" "bytes=$(pack_bytes "$work/m2i/.git")" \
    "historyRef=$(has_ref "$work/m2i" "refs/remotes/origin/$HR_REF")" \
    "defaultRef=$(has_ref "$work/m2i" "refs/remotes/origin/$HR_DEFAULT")" "error=$(err "$work/e")"
  rm -rf "$work/m2i"

  if [ "${M_EXTRA:-0}" = 1 ] && [ "$ok" = true ]; then
    # M2 in an existing clone: add the refspec, fetch with prune, then drop what is already there.
    local before after
    git -C "$work/m1" config --add remote.origin.fetch "^refs/heads/$HR_REF"
    git -C "$work/m1" fetch -q --prune 2>"$work/e"
    local kept
    kept=$(has_ref "$work/m1" "refs/remotes/origin/$HR_REF")
    before=$(dir_kb "$work/m1/.git")
    t=$(now_ms)
    git -C "$work/m1" update-ref -d "refs/remotes/origin/$HR_REF" 2>/dev/null
    git -C "$work/m1" reflog expire --expire=now --all
    git -C "$work/m1" gc -q --prune=now 2>>"$work/e"
    after=$(dir_kb "$work/m1/.git")
    emit M2 existing "historyRefAfterPrune=$kept" "gitKbBefore=$before" "gitKbAfter=$after" \
      "dropMs=$(( $(now_ms) - t ))" "historyRefAfterDrop=$(has_ref "$work/m1" "refs/remotes/origin/$HR_REF")" \
      "error=$(err "$work/e")"
  fi
  rm -rf "$work/m1"
}

m3() {
  local t ok g=$work/m3.git
  bare "$g"
  t=$(now_ms)
  if git -C "$g" fetch -q "${fetch_flags[@]}" --depth=1 "$HR_URL" "+refs/heads/$HR_REF:refs/xping/tip" 2>"$work/e"; then ok=true; else ok=false; fi
  local ms=$(( $(now_ms) - t ))
  local extra=()
  if [ "${M_EXTRA:-0}" = 1 ] && [ "$ok" = true ]; then
    # The pack split by kind: each kind packed alone from the received objects.
    local shards runs
    shards=$(git -C "$g" ls-tree -r refs/xping/tip -- stats | awk '{print $3}' | git -C "$g" pack-objects -q --stdout | wc -c | tr -d ' ')
    runs=$(git -C "$g" ls-tree -r refs/xping/tip -- runs | awk '{print $3}' | git -C "$g" pack-objects -q --stdout | wc -c | tr -d ' ')
    extra=("shardBytes=$shards" "runBytes=$runs" "runFiles=$(git -C "$g" ls-tree refs/xping/tip -- runs/ | wc -l | tr -d ' ')")
  fi
  emit M3 depth1 "ok=$ok" "ms=$ms" "bytes=$(pack_bytes "$g")" "${extra[@]}" "error=$(err "$work/e")"
  rm -rf "$g"
}

# check's read sequence (Spec 006 §9.1): blobless depth-1 fetch, list the tree, state.json,
# then one batch of 20 declarations' shards and the pending runs at their worst (~60).
m4() {
  local g=$work/m4.git t0 t ok=true
  bare "$g" promisor
  t0=$(now_ms); t=$t0
  if ! git -C "$g" fetch -q "${fetch_flags[@]}" --depth=1 --filter=blob:none origin "+refs/heads/$HR_REF:refs/xping/tip" 2>"$work/e"; then
    emit M4 sequence "ok=false" "step=blobless" "error=$(err "$work/e")"; rm -rf "$g"; return
  fi
  local ms1=$(( $(now_ms) - t )) b1
  b1=$(pack_bytes "$g")
  # F2: the blobless pack holds no blobs (a silent full fetch would hold them all).
  local blobs trees
  blobs=$(git -C "$g" cat-file --batch-all-objects --batch-check='%(objecttype)' | grep -c '^blob$')
  trees=$(git -C "$g" cat-file --batch-all-objects --batch-check='%(objecttype)' | grep -c '^tree$')
  emit F2 "blobless${M4_TAG:-}" "ok=true" "blobs=$blobs" "trees=$trees" "bytes=$b1" "ms=$ms1"

  t=$(now_ms)
  git -C "$g" ls-tree -r refs/xping/tip >"$work/tree"
  local ms2=$(( $(now_ms) - t ))

  local state_oid
  state_oid=$(awk '$4 == "stats/state.json" {print $3}' "$work/tree")
  t=$(now_ms)
  # One blob by id, as git's own lazy fetch asks for it: without the noop negotiation the client
  # sends the tip as a "have", and the server leaves out every blob reachable from it.
  printf '%s\n' "$state_oid" | git -C "$g" -c fetch.negotiationAlgorithm=noop fetch -q "${fetch_flags[@]}" --filter=blob:none --stdin origin 2>"$work/e" || ok=false
  local ms3=$(( $(now_ms) - t )) b3
  b3=$(( $(pack_bytes "$g") - b1 ))

  # 20 shards spread over the 256, plus the pending runs; the generator's tip is a Monday, so it
  # has one day pending (30): the 30 newest folded runs stand in for the second day (§9.2 M4).
  git -C "$g" cat-file blob "$state_oid" >"$work/state.json" 2>>"$work/e" || ok=false
  python3 - "$work/tree" "$work/state.json" >"$work/want" <<'PY'
import json, sys
tree = [l.rstrip("\n").split("\t") for l in open(sys.argv[1])]
oid = {path: meta.split()[2] for meta, path in tree}
shards = sorted(p for p in oid if p.startswith("stats/tests/"))
pick = [shards[i * len(shards) // 20] for i in range(20)] if len(shards) >= 20 else shards
state = json.load(open(sys.argv[2]))
folded = {f["path"]: f["startedAt"] for f in state["folded"]}
runs = [p for p in oid if p.startswith("runs/")]
pending = [p for p in runs if p not in folded]
newest = sorted((p for p in runs if p in folded), key=lambda p: (folded[p], p), reverse=True)
runs_read = pending + newest[: max(0, 60 - len(pending))]
print(f"# shards={len(pick)} pending={len(pending)} runs={len(runs_read)} retained={len(runs)}")
for p in pick + runs_read:
    print(oid[p])
PY
  local summary
  summary=$(head -n 1 "$work/want")
  t=$(now_ms)
  tail -n +2 "$work/want" | git -C "$g" -c fetch.negotiationAlgorithm=noop fetch -q "${fetch_flags[@]}" --filter=blob:none --stdin origin 2>"$work/e" || ok=false
  local ms4=$(( $(now_ms) - t )) total=$(( $(now_ms) - t0 )) b4
  b4=$(( $(pack_bytes "$g") - b1 - b3 ))
  local missing=0 o
  for o in $(tail -n +2 "$work/want"); do
    git -C "$g" cat-file -e "$o" 2>/dev/null || missing=$((missing + 1))
  done
  [ "$missing" = 0 ] || ok=false
  emit F1 "depth1${M4_TAG:-}" "ok=$(has_ref "$g" refs/xping/tip)"
  emit F3 "batch${M4_TAG:-}" "ok=$ok" "objects=$(( $(wc -l <"$work/want") - 1 ))" "missing=$missing" "fetches=1" "ms=$ms4" "bytes=$b4"
  emit M4 "sequence${M4_TAG:-}" "ok=$ok" "ms=$total" "bytes=$(pack_bytes "$g")" "fetches=3" \
    "bloblessMs=$ms1" "bloblessBytes=$b1" "treeMs=$ms2" "stateMs=$ms3" "stateBytes=$b3" \
    "batchMs=$ms4" "batchBytes=$b4" "plan=${summary#\# }" "error=$(err "$work/e")"

  if [ "${M_EXTRA:-0}" = 1 ]; then
    # F3's other method: lazy fetch through cat-file, one request per missing blob.
    local l=$work/lazy.git n
    bare "$l" promisor
    git -C "$l" fetch -q "${fetch_flags[@]}" --depth=1 --filter=blob:none origin "+refs/heads/$HR_REF:refs/xping/tip" 2>/dev/null
    tail -n +2 "$work/want" | head -n 21 >"$work/lazy"
    t=$(now_ms)
    GIT_TRACE2_EVENT="$work/trace" git -C "$l" cat-file --batch-check <"$work/lazy" >/dev/null 2>"$work/e"
    GIT_TRACE2_EVENT="$work/trace2" git -C "$l" cat-file --batch <"$work/lazy" >/dev/null 2>>"$work/e"
    local lms=$(( $(now_ms) - t ))
    n=$(cat "$work/trace" "$work/trace2" 2>/dev/null | grep '"event":"child_start"' | grep -c '"fetch"')
    emit F3 lazy "objects=$(wc -l <"$work/lazy" | tr -d ' ')" "fetches=$n" "ms=$lms" "error=$(err "$work/e")"
    rm -rf "$l"
  fi
  rm -rf "$g"
}

# The batch split by part, each from a fresh blobless clone, and the alternative of one fetch
# that brings the tree with every blob under a size limit (shards and state.json, not run files).
split() {
  local g=$work/sp.git t part
  for part in shards runs; do
    bare "$g" promisor
    git -C "$g" fetch -q "${fetch_flags[@]}" --depth=1 --filter=blob:none origin "+refs/heads/$HR_REF:refs/xping/tip" 2>/dev/null
    git -C "$g" ls-tree -r refs/xping/tip >"$work/tree"
    git -C "$g" cat-file blob "$(awk '$4 == "stats/state.json" {print $3}' "$work/tree")" >"$work/state.json" 2>/dev/null
    python3 - "$work/tree" "$work/state.json" "$part" >"$work/want" <<'PY2'
import json, sys
tree = [l.rstrip("\n").split("\t") for l in open(sys.argv[1])]
oid = {path: meta.split()[2] for meta, path in tree}
shards = sorted(p for p in oid if p.startswith("stats/tests/"))
folded = {f["path"]: f["startedAt"] for f in json.load(open(sys.argv[2]))["folded"]}
runs = [p for p in oid if p.startswith("runs/")]
pending = [p for p in runs if p not in folded]
newest = sorted((p for p in runs if p in folded), key=lambda p: (folded[p], p), reverse=True)
pick = [shards[i * len(shards) // 20] for i in range(20)] if sys.argv[3] == "shards" else pending + newest[: max(0, 60 - len(pending))]
for p in pick:
    print(oid[p])
PY2
    local b0
    b0=$(pack_bytes "$g")
    t=$(now_ms)
    git -C "$g" -c fetch.negotiationAlgorithm=noop fetch -q "${fetch_flags[@]}" --filter=blob:none --stdin origin <"$work/want" 2>"$work/e"
    emit SPLIT "batch-$part" "objects=$(wc -l <"$work/want" | tr -d ' ')" "ms=$(( $(now_ms) - t ))" "bytes=$(( $(pack_bytes "$g") - b0 ))" "error=$(err "$work/e")"
    rm -rf "$g"
  done
  bare "$g" promisor
  git -C "$g" config remote.origin.partialclonefilter blob:limit=300k
  t=$(now_ms)
  git -C "$g" fetch -q "${fetch_flags[@]}" --depth=1 --filter=blob:limit=300k origin "+refs/heads/$HR_REF:refs/xping/tip" 2>"$work/e"
  emit SPLIT "limit300k" "ms=$(( $(now_ms) - t ))" "bytes=$(pack_bytes "$g")" \
    "blobs=$(git -C "$g" cat-file --batch-all-objects --batch-check='%(objecttype)' | grep -c '^blob$')" "error=$(err "$work/e")"
  rm -rf "$g"
}

m5() {
  local t ok g=$work/m5.git
  bare "$g"
  t=$(now_ms)
  if git -C "$g" fetch -q "${fetch_flags[@]}" "$HR_URL" "+refs/heads/$HR_REF:refs/xping/tip" 2>"$work/e"; then ok=true; else ok=false; fi
  emit M5 full "ok=$ok" "ms=$(( $(now_ms) - t ))" "bytes=$(pack_bytes "$g")" \
    "commits=$(git -C "$g" rev-list --count refs/xping/tip 2>/dev/null || echo 0)" "error=$(err "$work/e")"
  rm -rf "$g"
}

case "${1:-all}" in
  checkout) checkout "${2:-.}" ;;
  all)
    : "${HR_URL:?HR_URL must be set}"
    emit F6 git "version=$(git --version | sed 's/^git version //')"
    m4; m3; m5; m1
    ;;
  m4)
    : "${HR_URL:?HR_URL must be set}"
    base=$M_JOB
    for i in $(seq 1 "${M_REPEAT:-1}"); do M_JOB="$base-$i" M4_TAG=-alone m4; done
    ;;
  split)
    : "${HR_URL:?HR_URL must be set}"
    for i in $(seq 1 "${M_REPEAT:-1}"); do M_JOB="${M_JOB%%-*}-$i" split; done
    ;;
  *) echo "unknown action $1" >&2; exit 64 ;;
esac
