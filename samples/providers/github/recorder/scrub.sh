#!/usr/bin/env bash
# Scrubs recorded GitHub fixtures (Spec 047 §3.2). Run by a maintainer, never in CI or tests.
#
#   scrub.sh <dir> <names-file>          rewrites every env and *.json file under <dir> in place
#   scrub.sh --check <dir> <names-file>  fails when a real name or id is left
#
# The names file stays outside the repo. One line per name: <kind> <name> <id>, where <kind> is
# maintainer, contributor, org, repo or fork, and <id> is the numeric id or "-". An account may have
# several lines (its login, its display name).
set -euo pipefail

check=false
if [ "${1:-}" = --check ]; then check=true; shift; fi
[ $# -eq 2 ] || { sed -n '2,10p' "$0" >&2; exit 64; }
dir=$1
names_file=$2

if $check; then
  failed=0
  while read -r kind name id; do
    [ -n "$kind" ] || continue
    if grep -rliF -- "$name" "$dir" >&2; then echo "a $kind name is left in the files above" >&2; failed=1; fi
    if find "$dir" | grep -iF -- "$name" >&2; then echo "a $kind name is left in the paths above" >&2; failed=1; fi
    if [ "$id" != - ] && grep -rlE -- "(^|[^0-9])$id([^0-9]|\$)" "$dir" >&2; then
      echo "a $kind id is left in the files above" >&2; failed=1
    fi
  done < "$names_file"
  if grep -rlE -- '(gh[pousr]_|github_pat_)[A-Za-z0-9]' "$dir" >&2; then echo "a token is left in the files above" >&2; failed=1; fi
  exit $failed
fi

# Longest name first, so that a name inside another one doesn't break it up.
names=$(jq -Rn '[inputs | select(length > 0) | capture("^(?<kind>\\S+) (?<name>\\S+) (?<id>\\S+)$")] | sort_by(-(.name | length))' "$names_file")

# shellcheck disable=SC2016
common='
  def placeholder: {maintainer: "maintainer", contributor: "contributor", org: "xping-fixtures", repo: "context-fixtures", fork: "context-fixtures"}[.kind];
  def number: {maintainer: 1, contributor: 2, org: 3, repo: 4, fork: 5}[.kind];
  def literal: gsub("(?<c>[^A-Za-z0-9])"; "\\\(.c)");
  def names: reduce $names[] as $n (.; gsub($n.name | literal; $n | placeholder; "i"))
    | reduce ($names[] | select(.id != "-")) as $n (.; gsub("(?<![0-9])" + $n.id + "(?![0-9])"; $n | number | tostring));
'

# shellcheck disable=SC2016
json="$common"'
  def ids: (map(.)) as $x | reduce $x[] as $v ({}; if has($v) then . else . + {($v): "N_\(length + 1)"} end);
  ([.. | objects | to_entries[] | select(.key | endswith("node_id")) | .value | strings] | ids) as $nodes
  | walk(
      if type == "object" then
        (if (.email | type) == "string" then
           (.username // .login // .name) as $login
           | .email = ($login | gsub(" "; "-")) + "@example.com"
           | if (.name | type) == "string" then .name = $login else . end
         else . end)
        | with_entries(
            if (.key | endswith("node_id")) and (.value | type) == "string" then .value = $nodes[.value]
            elif (.key | IN("avatar_url", "gravatar_id")) then .value = ""
            else . end)
        | if has("request") and has("headers") then
            .headers |= with_entries(select(.key | ascii_downcase | IN("set-cookie", "x-github-request-id") | not))
          else . end
      elif type == "string" then
        gsub("(?<![A-Za-z0-9._+-])(?!git@github\\.com)[A-Za-z0-9._+-]+@(?!example\\.com)[A-Za-z0-9-]+(\\.[A-Za-z0-9-]+)+"; "person@example.com") | names
      elif type == "number" then
        . as $n | (first($names[] | select(.id == ($n | tostring)) | number) // $n)
      else . end)
'

find "$dir" \( -name env -o -name '*.json' \) -type f | while read -r file; do
  if [ "$(basename "$file")" = env ]; then
    jq -Rr --argjson names "$names" "$common"' names' "$file" > "$file.tmp"
  else
    jq --argjson names "$names" "$json" "$file" > "$file.tmp"
  fi
  mv "$file.tmp" "$file"
done
