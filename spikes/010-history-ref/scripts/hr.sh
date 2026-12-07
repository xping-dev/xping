#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Spec 010 spike: read and write the history ref with plain git, the way
# Spec 026 will. Throwaway; not shipped.
#
# Usage: hr.sh <append|force|delete|read|version|f4> [name]
#
# Environment (the secret only ever arrives through the environment):
#   HR_URL        history remote (https://… or git@…:…)
#   HR_REF        branch, default xping-history
#   HR_AUTH       none | basic | bearer | ssh       (default none)
#   HR_USER       basic-auth user name              (default x-access-token)
#   HR_SECRET     token for basic/bearer
#   HR_SSH_KEY    private key text for ssh
#   HR_CHECK      check ID printed in the result line (T1, T3, P3, …)
#   HR_MESSAGE    commit message                    (default "xping record: spike [skip ci]")
#   HR_PUSH_OPTS  extra push options, e.g. "-o ci.skip"
#   HR_FILTER     fetch filter, e.g. blob:none (a partial clone; append writes on it as Spec 026)
#   F4_PROCS      f4: writers in parallel in this job  (default 1)
#   F4_COUNT      f4: appends per writer               (default 4)
#   F4_TAG        f4: run-file name prefix, unique per job
#
# Prints one line per outcome: RESULT <check> <outcome> <detail>.
# Never prints a credential: git is run without tracing, and the header
# value is registered as a mask with the CI before it exists in any variable
# the CI could log.

set -uo pipefail

: "${HR_URL:?HR_URL must be set}"
HR_REF=${HR_REF:-xping-history}
HR_CHECK=${HR_CHECK:-?}
HR_MESSAGE=${HR_MESSAGE:-"xping record: spike [skip ci]"}

export LC_ALL=C GIT_TERMINAL_PROMPT=0 GIT_ASKPASS=
unset GIT_CONFIG_PARAMETERS GIT_TRACE GIT_CURL_VERBOSE GIT_TRACE_CURL GIT_TRACE_PACKET

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export GIT_DIR="$work/repo.git"
git init -q --bare "$GIT_DIR"
if [ -n "${HR_FILTER:-}" ]; then
  # A partial clone, as Spec 026 reads and writes: the tip's trees only, blobs on demand.
  git config core.repositoryformatversion 1
  git config extensions.partialclone origin
  git remote add origin "$HR_URL"
  git config remote.origin.promisor true
  git config remote.origin.partialclonefilter "$HR_FILTER"
fi

result() {
  printf 'RESULT %s %s %s\n' "$HR_CHECK" "$1" "${2:-}"
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '| %s | %s | %s |\n' "$HR_CHECK" "$1" "${2:-}" >>"$GITHUB_STEP_SUMMARY"
  fi
  if [ -n "${HR_RESULTS:-}" ]; then
    printf '%s\t%s\t%s\n' "$HR_CHECK" "$1" "${2:-}" >>"$HR_RESULTS"
  fi
}

mask() {
  if [ -n "${GITHUB_ACTIONS:-}" ]; then echo "::add-mask::$1"; fi
  if [ -n "${TF_BUILD:-}" ]; then echo "##vso[task.setvariable variable=hr_mask_$RANDOM;issecret=true]$1"; fi
}

# One line of git's output, without anything that looks like a URL credential.
first_error() {
  grep -E 'error|fatal|rejected|denied|remote: ' "$1" | grep -v '^remote: *$' | head -n 3 \
    | sed -E 's#://[^/@ ]+@#://***@#g' | tr '\n' ' ' | cut -c1-300
}

cfg_n=0
cfg() {
  export "GIT_CONFIG_KEY_$cfg_n=$1" "GIT_CONFIG_VALUE_$cfg_n=$2"
  cfg_n=$((cfg_n + 1))
}

case "${HR_AUTH:-none}" in basic|bearer) [ -n "${HR_SECRET:-}" ] || { result no-credential "HR_SECRET is empty"; exit 0; } ;; esac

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
  ssh)
    printf '%s\n' "${HR_SSH_KEY:?}" >"$work/key"
    chmod 600 "$work/key"
    export GIT_SSH_COMMAND="ssh -i $work/key -o IdentitiesOnly=yes -o StrictHostKeyChecking=accept-new -o UserKnownHostsFile=$work/known_hosts -o BatchMode=yes"
    ;;
  none) ;;
  *) echo "unknown HR_AUTH" >&2; exit 64 ;;
esac
# Last, so no helper from any config file can supply a credential.
cfg credential.helper ""
export GIT_CONFIG_COUNT=$cfg_n

export GIT_AUTHOR_NAME=xping GIT_AUTHOR_EMAIL=history@xping.invalid
export GIT_COMMITTER_NAME=xping GIT_COMMITTER_EMAIL=history@xping.invalid

# Fetch the tip into refs/xping/tip. Sets $tip (empty when the ref is missing).
# Returns 1 on any other failure.
fetch_tip() {
  local src=$HR_URL
  [ -n "${HR_FILTER:-}" ] && src=origin
  git update-ref -d refs/xping/tip 2>/dev/null || true
  # shellcheck disable=SC2086 # HR_FILTER is one word or empty
  if git fetch -q --no-tags --no-write-fetch-head --recurse-submodules=no --depth=1 \
      ${HR_FILTER:+--filter=$HR_FILTER} "$src" "+refs/heads/$HR_REF:refs/xping/tip" 2>"$work/fetch.err"; then
    tip=$(git rev-parse refs/xping/tip)
    return 0
  fi
  tip=
  grep -q "couldn't find remote ref" "$work/fetch.err" && return 0
  return 1
}

commit_on() { # parent-or-empty path content → commit id
  # Trees from mktree --missing, as Spec 026 builds them: on a blobless fetch the parent's
  # blobs are absent, and write-tree would fetch every one of them lazily, one request each.
  # Only two levels are needed: <dir>/<file> under the root.
  local parent=$1 content=$3 dir=${2%%/*} file=${2#*/} blob sub root
  blob=$(printf '%s\n' "$content" | git hash-object -w --stdin)
  if [ -n "$parent" ]; then
    sub=$( { git ls-tree "$parent:$dir" 2>/dev/null; printf '100644 blob %s\t%s\n' "$blob" "$file"; } | git mktree --missing)
    root=$( { git ls-tree "$parent" | awk -F'\t' -v d="$dir" '$2 != d'; printf '040000 tree %s\t%s\n' "$sub" "$dir"; } | git mktree --missing)
  else
    local meta
    meta=$(printf '{"schemaVersion":"1.0","kind":"meta"}\n' | git hash-object -w --stdin)
    sub=$(printf '100644 blob %s\t%s\n' "$blob" "$file" | git mktree --missing)
    root=$(printf '100644 blob %s\tmeta.json\n040000 tree %s\t%s\n' "$meta" "$sub" "$dir" | git mktree --missing)
  fi
  git commit-tree --no-gpg-sign ${parent:+-p "$parent"} -m "$HR_MESSAGE" "$root"
}

push() { # [--force] refspec → 0 ok, 1 rejected-by-race, 2 refused
  local force=
  if [ "$1" = --force ]; then force=--force; shift; fi
  # shellcheck disable=SC2086 # HR_PUSH_OPTS is a list of options
  if git push --porcelain --no-verify $force ${HR_PUSH_OPTS:-} "$HR_URL" "$1" >"$work/push.out" 2>"$work/push.err"; then
    return 0
  fi
  cat "$work/push.out" >>"$work/push.err"
  if grep -qE 'fetch first|non-fast-forward|incorrect old value|cannot lock ref|failed to update ref|reference already exists|TF401028' "$work/push.err"; then
    return 1
  fi
  return 2
}

action=${1:?usage: hr.sh <append|force|delete|read|version|f4> [name]}
name=${2:-$(date -u +%Y%m%dT%H%M%S)-$$}

case "$action" in
  version)
    result git "$(git --version | sed 's/^git version //')"
    ;;

  read)
    start=$(date +%s%N)
    if fetch_tip; then
      ms=$(( ($(date +%s%N) - start) / 1000000 ))
      if [ -n "$tip" ]; then
        result read-ok "tip=${tip:0:12} files=$(git ls-tree -r --name-only "$tip" | wc -l | tr -d ' ') ${ms}ms"
      else
        result read-missing "ref $HR_REF not found"
      fi
    else
      result read-failed "$(first_error "$work/fetch.err")"
    fi
    ;;

  append)
    for try in 1 2 3 4 5; do
      if ! fetch_tip; then
        result fetch-failed "$(first_error "$work/fetch.err")"
        exit 0
      fi
      commit=$(commit_on "$tip" "runs/$name.json" "{\"run\":\"$name\"}")
      # Never push an empty source: ":ref" deletes the ref.
      [ -n "$commit" ] || { result commit-failed "tries=$try"; exit 0; }
      push "$commit:refs/heads/$HR_REF"
      case $? in
        0) result "$([ -n "$tip" ] && echo appended || echo created)" "commit=${commit:0:12} tries=$try"; exit 0 ;;
        1) sleep $((try)) ;;
        2) result push-refused "$(first_error "$work/push.err")"; exit 0 ;;
      esac
    done
    result push-retries-exhausted "tries=5"
    ;;

  force)
    # An orphan commit over the tip: a rewrite, as an attacker would push it.
    if ! fetch_tip; then result fetch-failed "$(first_error "$work/fetch.err")"; exit 0; fi
    commit=$(commit_on "" "runs/forced-$name.json" "{\"forced\":true}")
    [ -n "$commit" ] || { result commit-failed ""; exit 0; }
    push --force "$commit:refs/heads/$HR_REF"
    case $? in
      0) result force-accepted "tip was ${tip:0:12}, now ${commit:0:12}" ;;
      *) result force-refused "$(first_error "$work/push.err")" ;;
    esac
    ;;

  delete)
    push ":refs/heads/$HR_REF"
    case $? in
      0) result delete-accepted "" ;;
      *) result delete-refused "$(first_error "$work/push.err")" ;;
    esac
    ;;

  f4)
    # F4: concurrent appends, each through the append loop above; one line per append, with its time.
    for p in $(seq 1 "${F4_PROCS:-1}"); do
      (
        for i in $(seq 1 "${F4_COUNT:-4}"); do
          s=$(date +%s%N)
          line=$(HR_CHECK=F4 HR_RESULTS='' GITHUB_STEP_SUMMARY='' bash "$0" append "f4-${F4_TAG:-x}-$p-$i")
          printf '%s ms=%d\n' "$line" $(( ($(date +%s%N) - s) / 1000000 ))
        done
      ) &
    done
    wait
    ;;

  *) echo "unknown action $action" >&2; exit 64 ;;
esac
