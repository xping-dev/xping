#!/usr/bin/env bash
# Scrubs recorded Azure DevOps fixtures (Spec 048 §3.2). Run by a maintainer, never in CI or tests.
#
#   scrub.sh <dir> <names-file>          rewrites every env, *.env and *.json file under <dir> in place
#   scrub.sh --check <dir> <names-file>  fails when a real name, email, GUID, descriptor or token is left
#
# The names file stays outside the repo. One line per name: <kind> <name>, where <kind> is org, project,
# project2, repo, fork, gh-owner, gh-repo, maintainer, contributor, agent or agent-home, and <name> may
# hold spaces. An account has several lines: its login, its display name, its email. Scrub env and API
# files together: one run numbers the GUIDs of all files with one map.
set -euo pipefail

check=false
if [ "${1:-}" = --check ]; then check=true; shift; fi
[ $# -eq 2 ] || { sed -n '2,11p' "$0" >&2; exit 64; }
dir=$1
names_file=$2

[ -d "$dir" ] || { echo "$dir is not a directory" >&2; exit 66; }

# Longest name first, so that a name inside another one doesn't break it up. A line that doesn't parse
# fails here: a name skipped in silence would be a name left in the fixtures. A name that a URL encodes
# (a space, an '@') is looked for in both forms.
names=$(jq -Rn '[inputs | sub("\r$"; "") | select(test("\\S"))
  | capture("^(?<kind>org|project|project2|repo|fork|gh-owner|gh-repo|maintainer|contributor|agent|agent-home) +(?<name>\\S(.*\\S)?) *$")
    // error("not a \"<kind> <name>\" line: " + .)]
  | if length == 0 then error("the names file is empty") else . end
  | map(., {kind, name: (.name | @uri)}) | unique | sort_by(-(.name | length))' "$names_file")

guid='[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}'
descriptor='(aad|aadgp|aadsp|msa|vssgp|svc|bnd|s2s|acs|imp|ucs|uns)\.[A-Za-z0-9_-]{16,}'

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

  # unlisted <what> <pattern> <allowed>: every match of the pattern must be an allowed one.
  unlisted() {
    local found status=0
    found=$(grep -rohE -- "$2" "$dir") || status=$?
    [ "$status" -le 1 ] || { echo "grep failed ($status)" >&2; exit 66; }
    found=$(grep -vE -- "$3" <<< "$found" | sort -u || true)
    if [ -n "$found" ]; then printf '%s\n%s is left\n' "$found" "$1" >&2; failed=1; fi
  }

  paths=$(find "$dir")
  while IFS=$'\t' read -r kind name; do
    left "a $kind name" -rliF -- "$name" "$dir"
    left "a $kind name" -iF -- "$name" <<< "$paths"
  done < <(jq -r '.[] | [.kind, .name] | join("\t")' <<< "$names")
  # Base64 JSON: a token's segments, or the sign-in redirect's context, which holds a GUID.
  left "a token or encoded JSON" -rlE -- 'eyJ[A-Za-z0-9_-]{8,}|^SYSTEM_ACCESSTOKEN=' "$dir"
  left "a descriptor" -rlE -- "(^|[^A-Za-z0-9])$descriptor" "$dir"
  unlisted "a GUID" "$guid" '^00000000-0000-0000-0000-[0-9]{12}$'
  unlisted "an email" '[A-Za-z0-9._+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+' '@(example\.com|dev\.azure\.com|github\.com)$'
  exit $failed
fi

files=()
while IFS= read -r file; do files+=("$file"); done < <(find "$dir" \( -name env -o -name '*.env' -o -name '*.json' \) -type f | LC_ALL=C sort)
[ ${#files[@]} -gt 0 ] || { echo "no fixture files in $dir" >&2; exit 66; }

# Every GUID and identity descriptor of all files, numbered in order of first appearance. Placeholders of
# an earlier run are kept and counting goes on after them, so scrubbing a folder again adds to its map.
maps=$(cat "${files[@]}" | jq -Rn --arg guid "$guid" --arg descriptor "$descriptor" '
  def number($prefix; $width): reduce .new[] as $v ({n: .last, map: {}};
      if .map | has($v) then . else .n += 1 | .map[$v] = $prefix + (.n | tostring | if length < $width then "0" * ($width - length) + . else . end) end) | .map;
  [inputs] as $lines
  | [$lines[] | scan($guid) | ascii_downcase] as $guids
  | [$lines[] | match("(?<![A-Za-z0-9])" + $descriptor; "g") | .string] as $descriptors
  | {
      guids: ({
          new: [$guids[] | select(test("^00000000-0000-0000-0000-[0-9]{12}$") | not)],
          last: ([$guids[] | select(test("^00000000-0000-0000-0000-[0-9]{12}$")) | .[24:] | tonumber] | max // 0)
        } | number("00000000-0000-0000-0000-"; 12)),
      descriptors: ({
          new: $descriptors,
          last: ([$lines[] | scan("(?<![A-Za-z0-9])D_([0-9]+)") | .[0] | tonumber] | max // 0)
        } | number("D_"; 1))
    }')

# shellcheck disable=SC2016
common='
  def placeholder: {org: "xping-fixtures", project: "ContextFixtures", project2: "OpsFixtures", repo: "context-fixtures",
      fork: "context-fixtures-fork", "gh-owner": "fixtures-owner", "gh-repo": "context-fixtures-gh",
      maintainer: "maintainer", contributor: "contributor", agent: "agent-1", "agent-home": "/agent"}[.kind]
    + if (.kind | IN("maintainer", "contributor")) and (.name | contains("@")) then "@example.com" else "" end;
  def literal: gsub("(?<c>[^A-Za-z0-9])"; "\\\(.c)");
  def emails: gsub("(?<![A-Za-z0-9._+-])(?!git@github\\.com)[A-Za-z0-9._+-]+@(?!example\\.com|dev\\.azure\\.com)[A-Za-z0-9-]+(\\.[A-Za-z0-9-]+)+"; "person@example.com");
  def ids: gsub("(?<g>" + $guid + ")"; (.g | ascii_downcase) as $g | $maps.guids[$g] // $g)
    | gsub("(?<![A-Za-z0-9])(?<d>" + $descriptor + ")"; $maps.descriptors[.d]);
  # The sign-in redirect encodes the organization in these two parameters. A token is not rewritten: --check fails on it.
  def encoded: gsub("(?<k>\\b(context|ctx)=)eyJ[A-Za-z0-9_-]+(?![A-Za-z0-9_.-])"; .k + "scrubbed");
  def clean: reduce $names[] as $n (.; gsub($n.name | literal; $n | placeholder; "i")) | encoded | emails | ids;
  # A display name becomes its login. One that is neither a listed account nor a service is a person left out of the names file.
  def person: clean
    | if test("contributor") then "contributor" elif test("maintainer") then "maintainer"
      elif . == "" or test("^(Microsoft\\.|Azure |GitHub)|Build Service|Project Collection|^\\[|^[0-9]+$|00000000-0000|\\$\\(") then .
      else "person" end;
'

# shellcheck disable=SC2016
env_file="$common"'
  # All lines in one program: an error in any of them fails the run, so no line is dropped in silence.
  [inputs
  | (capture("^(?<key>[^=]+)=(?<value>.*)$") // error("not a KEY=value line"))
  | if .key == "SYSTEM_ACCESSTOKEN" then error("the token was recorded")
    elif (.key | test("REQUESTEDFOR|QUEUEDBY|AUTHOR")) and (.key | test("EMAIL|ID$") | not) then .value |= person
    else .value |= clean end
  | .key + "=" + .value]
  | .[]
'

# shellcheck disable=SC2016
json="$common"'
  walk(
    if type == "object" then
      with_entries(
        if (.key | IN("displayName", "providerDisplayName", "customDisplayName")) and (.value | type) == "string" then .value |= person
        elif (.key | IN("author", "committer", "pusher")) and (.value | type) == "object" and (.value.name? | type) == "string"
          then .value.name |= person
        elif .key == "imageUrl" then .value = ""
        elif .key == "avatar" and (.value | type) == "object" then .value = {href: ""}
        else .key |= clean end)
      | if has("request") and has("headers") then
          .headers |= with_entries(select(.key | ascii_downcase | IN("set-cookie", "activityid", "x-tfs-session", "x-tfs-processid",
            "x-vss-e2eid", "x-vss-senderdeploymentid", "x-msedge-ref", "request-context", "x-vss-userdata") | not))
        else . end
    elif type == "string" then clean
    else . end)
'

for file in "${files[@]}"; do
  args=(--argjson names "$names" --argjson maps "$maps" --arg guid "$guid" --arg descriptor "$descriptor")
  case $file in
    *.json) jq "${args[@]}" "$json" "$file" > "$file.tmp" ;;
    *) jq -nRr "${args[@]}" "$env_file" "$file" > "$file.tmp" ;;
  esac || { rm -f "$file.tmp"; echo "$file was not scrubbed" >&2; exit 65; }
  mv "$file.tmp" "$file"
done
