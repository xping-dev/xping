#!/usr/bin/env bash
# Scrubs recorded GitHub fixtures (Spec 047 §3.2). Run by a maintainer, never in CI or tests.
#
#   scrub.sh <dir> <names-file>          rewrites every env and *.json file under <dir> in place
#   scrub.sh --check <dir> <names-file>  fails when a real name or id is left
#
# The names file stays outside the repo. One line per name: <kind> <name> <id>, where <kind> is
# maintainer, contributor, org, repo or fork, <name> may hold spaces, and <id> is the numeric id or
# "-". An account may have several lines (its login, its display name).
set -euo pipefail

check=false
if [ "${1:-}" = --check ]; then check=true; shift; fi
[ $# -eq 2 ] || { sed -n '2,10p' "$0" >&2; exit 64; }
dir=$1
names_file=$2

[ -d "$dir" ] || { echo "$dir is not a directory" >&2; exit 66; }

# Longest name first, so that a name inside another one doesn't break it up. A line that doesn't parse
# fails here: a name skipped in silence would be a name left in the fixtures.
names=$(jq -Rn '[inputs | sub("\r$"; "") | select(test("\\S"))
  | capture("^(?<kind>maintainer|contributor|org|repo|fork) +(?<name>\\S(.*\\S)?) +(?<id>[0-9]+|-)$")
    // error("not a \"<kind> <name> <id>\" line: " + .)]
  | if length == 0 then error("the names file is empty") else sort_by(-(.name | length)) end' "$names_file")

if $check; then
  failed=0

  # left <what> <grep arguments>: a match fails the check, and so does a grep that can't read a file.
  left() {
    local what=$1 status=0
    shift
    grep "$@" >&2 || status=$?
    case $status in
      0) echo "$what is left in the files or paths above" >&2; failed=1 ;;
      1) ;;
      *) echo "grep failed ($status)" >&2; exit 66 ;;
    esac
  }

  paths=$(find "$dir")
  while IFS=$'\t' read -r kind name id; do
    left "a $kind name" -rliF -- "$name" "$dir"
    left "a $kind name" -iF -- "$name" <<< "$paths"
    if [ "$id" != - ]; then left "a $kind id" -rlE -- "(^|[^0-9])$id([^0-9]|\$)" "$dir"; fi
  done < <(jq -r '.[] | [.kind, .name, .id] | join("\t")' <<< "$names")
  left "a token" -rlE -- '(gh[pousr]_|github_pat_)[A-Za-z0-9]' "$dir"
  exit $failed
fi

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
