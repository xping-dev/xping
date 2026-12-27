#!/usr/bin/env bash
# Scrubs recorded GitLab fixtures (Spec 049 §3.2). Run by a maintainer, never in CI or tests.
#
#   scrub.sh <dir> <names-file>          rewrites every env and *.json file under <dir> in place
#   scrub.sh --check <dir> <names-file>  fails when a real name, id, email or token is left
#
# The names file stays outside the repo. One line per name: <kind> <name> <id>, where <kind> is group,
# project, private, maintainer, contributor, api-bot, read-bot, history-bot, person (a display name),
# namespace (an id only, name "-") or domain (checked, never rewritten); <name> may hold spaces; <id> is
# the account's numeric user id or "-". An account has several lines: its login, its email. Scrub env
# and API files together: one run numbers the accounts no line names.
set -euo pipefail

check=false
if [ "${1:-}" = --check ]; then check=true; shift; fi
[ $# -eq 2 ] || { sed -n '2,11p' "$0" >&2; exit 64; }
dir=$1
names_file=$2

[ -d "$dir" ] || { echo "$dir is not a directory" >&2; exit 66; }

# Longest name first, so that a name inside another one doesn't break it up. A line that doesn't parse
# fails here: a name skipped in silence would be a name left in the fixtures. A name that a URL encodes
# (a project path's '/', an email's '@') is looked for in both forms.
names=$(jq -Rn '[inputs | sub("\r$"; "") | select(test("\\S"))
  | capture("^(?<kind>group|project|private|maintainer|contributor|api-bot|read-bot|history-bot|person|namespace|domain) +(?<name>\\S(.*\\S)?) +(?<id>[0-9]+|-)$")
    // error("not a \"<kind> <name> <id>\" line: " + .)]
  | if length == 0 then error("the names file is empty") else . end
  | map(., (select(.name != "-" and (.name | @uri) != .name) | {kind, name: (.name | @uri), id: "-"})) | unique
  | sort_by(-(.name | length))' "$names_file")

tokens='glpat-|glcbt-|glrt-|glptt-|gldt-|glft-|gloas-|gitlab-ci-token:|eyJ[A-Za-z0-9_-]{8,}\.'
denied='CI_JOB_TOKEN|CI_BUILD_TOKEN|CI_REGISTRY_PASSWORD|CI_DEPENDENCY_PROXY_PASSWORD|CI_DEPLOY_PASSWORD|CI_REPOSITORY_URL|CI_JOB_JWT[A-Z0-9_]*'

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
    if [ "$name" != - ]; then
      left "a $kind name" -rliF -- "$name" "$dir"
      left "a $kind name" -iF -- "$name" <<< "$paths"
    fi
    if [ "$id" != - ]; then left "a $kind id" -rlE -- "(^|[^0-9])$id([^0-9]|\$)" "$dir"; fi
  done < <(jq -r '.[] | [.kind, .name, .id] | join("\t")' <<< "$names")
  left "a token" -rlE -- "$tokens" "$dir"
  left "a denied variable" -rlE -- "^($denied)=" "$dir"
  # unlisted <what> <pattern> <allowed>: every match of the pattern must be an allowed one.
  unlisted() {
    local found status=0
    found=$(grep -rohE -- "$2" "$dir") || status=$?
    [ "$status" -le 1 ] || { echo "grep failed ($status)" >&2; exit 66; }
    found=$(grep -vE -- "$3" <<< "$found" | sort -u || true)
    if [ -n "$found" ]; then printf '%s\n%s is left\n' "$found" "$1" >&2; failed=1; fi
  }
  unlisted "a runner token" '^CI_RUNNER_SHORT_TOKEN=.*' '^CI_RUNNER_SHORT_TOKEN=xxxxxxxx$'
  unlisted "an email" '[A-Za-z0-9._+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+' '@example\.com$|^git@gitlab\.com$'
  # A SHA keeps its recorded value: a name in it would be a name the scrub skipped on purpose.
  bad=$(grep -rhE --include env -- '^[A-Z0-9_]+_SHA=' "$dir" \
    | grep -vE '^[A-Z0-9_]+_SHA=([0-9a-f]{40}|[0-9a-f]{64})?$' | grep -vE '^CI_COMMIT_SHORT_SHA=[0-9a-f]{8,}$' || true)
  if [ -n "$bad" ]; then printf '%s\na SHA of another shape is left\n' "$bad" >&2; failed=1; fi
  exit $failed
fi

files=()
while IFS= read -r file; do files+=("$file"); done < <(find "$dir" \( -name env -o -name '*.json' \) -type f | LC_ALL=C sort)
[ ${#files[@]} -gt 0 ] || { echo "no fixture files in $dir" >&2; exit 66; }

# User ids: a listed account's is fixed by its kind; any other account's (one GitLab runs, such as
# Duo's) gets 6 to 9 in order of first appearance across all files, so one run maps it once.
known=$(jq -c '[.[] | select(.id != "-") | {(.id): .kind}] | add // {}' <<< "$names")
others=$(for file in "${files[@]}"; do
    if [[ $file == *.json ]]; then jq -c '.. | objects | select(has("username") and (.id | type) == "number") | .id' "$file"; fi
  done | jq -sc --argjson known "$known" '[.[] | tostring | select($known[.] == null)] | reduce .[] as $id ([]; if index($id) then . else . + [$id] end)
    | if length > 4 then error("more than four unlisted accounts: list them") else to_entries | map({(.value): (.key + 6)}) | add // {} end')

# shellcheck disable=SC2016
common='
  def placeholder: {group: "xping-fixtures", project: "context-fixtures", private: "private-fixtures", maintainer: "maintainer",
      contributor: "contributor", "api-bot": "xping-bot", "read-bot": "xping-read-bot", "history-bot": "xping-history-bot",
      person: "person", namespace: "namespace", domain: "example.com"}[.kind]
    + if (.kind | IN("maintainer", "contributor", "api-bot", "read-bot", "history-bot")) and (.name | test("@|%40")) then "@example.com" else "" end;
  def number: {maintainer: 1, contributor: 2, "api-bot": 3, "read-bot": 4, "history-bot": 5, namespace: 10}[.kind];
  def literal: gsub("(?<c>[^A-Za-z0-9])"; "\\\(.c)");
  # A bare number equal to a listed user id (author_id, creator_id) is that account'"'"'s.
  def listed: tostring | if $known[.] then {kind: $known[.]} | number else tonumber end;
  def userid: tostring | if $known[.] then {kind: $known[.]} | number elif $others[.] then $others[.] else tonumber end;
  def names: reduce ($names[] | select(.name != "-" and .kind != "domain")) as $n (.; gsub($n.name | literal; $n | placeholder; "i"));
  def ids: reduce ($names[] | select(.id != "-")) as $n (.; gsub("(?<![0-9])" + $n.id + "(?![0-9])"; $n | number | tostring));
  # An email is its account placeholder at example.com; one of nobody listed is a person. The SSH clone
  # URL (git@gitlab.com) is not an email.
  def emails: gsub("(?<![A-Za-z0-9._+-])(?!git@gitlab\\.com)(?<local>[A-Za-z0-9._+-]+)@(?!example\\.com)[A-Za-z0-9-]+(\\.[A-Za-z0-9-]+)+";
      ((.local | capture("(?<p>maintainer|contributor|xping-read-bot|xping-history-bot|xping-bot)") | .p) // "person") + "@example.com");
  def clean: names | ids | emails;
'

# shellcheck disable=SC2016
env_file="$common"'
  # All lines in one program: an error in any of them fails the run, so no line is dropped in silence.
  [inputs | (capture("^(?<key>[A-Za-z_][A-Za-z0-9_]*)=(?<value>.*)$") // error("not a KEY=value line: " + .))
    | if .key | test("^(" + $denied + ")$") then error(.key + " was recorded") else . end] as $lines
  | ($lines | map({(.key): .value}) | add) as $raw
  | ($raw.GITLAB_USER_LOGIN // "" | clean) as $login
  | $lines[]
  | if .key | test("_SHA$") then .
    elif .key == "CI_RUNNER_SHORT_TOKEN" then .value = "xxxxxxxx"
    elif .key == "GITLAB_USER_ID" then .value |= (tonumber | userid | tostring)
    elif .key == "GITLAB_USER_NAME" then .value = $login
    # "Name <email>": the name becomes the email'"'"'s account.
    elif .key == "CI_COMMIT_AUTHOR" then .value |= (clean | ((capture("<(?<l>[^@>]+)@") | .l) // "person") as $l | sub("^[^<]*<"; $l + " <"))
    else .value |= clean end
  | .key + "=" + .value
'

# shellcheck disable=SC2016
json="$common"'
  walk(
    if type == "object" then
      (if has("username") and (.id | type) == "number" then
         .id |= userid
         | (.username | clean) as $login
         | (if (.name | type) == "string" then .name = $login else . end)
         | (if has("email") then .email = $login + "@example.com" else . end)
         | (if has("public_email") then .public_email = (if (.public_email // "") == "" then .public_email else $login + "@example.com" end) else . end)
       else . end)
      | with_entries(if .key == "avatar_url" and (.value | type) == "string" then .value = "" else . end)
      | if has("request") and has("headers") then
          .headers |= with_entries(select(.key | ascii_downcase | IN("set-cookie", "x-request-id", "x-gitlab-meta", "cf-ray", "gitlab-lb", "gitlab-sv") | not))
        else . end
    elif type == "string" then clean
    elif type == "number" then listed
    else . end)
'

for file in "${files[@]}"; do
  args=(--argjson names "$names" --argjson known "$known" --argjson others "$others" --arg denied "$denied")
  case $file in
    *.json) jq "${args[@]}" "$json" "$file" > "$file.tmp" ;;
    *) jq -nRr "${args[@]}" "$env_file" "$file" > "$file.tmp" ;;
  esac || { rm -f "$file.tmp"; echo "$file was not scrubbed" >&2; exit 65; }
  mv "$file.tmp" "$file"
done
