# Spec 049 §8: run by record-api in record-context.yml. rec <name> <method> <path> <token-header> [body]
# saves one response as api/<name>.json, in Spec 047 §8's format. Tokens go into request headers
# only, never into a file; headers that carry a correlation id or a cookie are dropped here.
#
# With RECORD_API_TOKEN (api scope) it records the note client's calls on MR $MR_IID; with only
# RECORD_READ_API_TOKEN (read_api) it records notes-forbidden. PRIVATE_PROJECT names the private
# project for unauthenticated.
set -eu

rec() {
  name=$1 method=$2 path=$3 auth=$4 data=${5:-}
  set -- -sS -D headers.txt -o body.json -w '%{http_code}' -X "$method" -H "Accept: application/json"
  [ -n "$auth" ] && set -- "$@" -H "$auth"
  [ -n "$data" ] && set -- "$@" -H "Content-Type: application/json" --data "$data"
  status=$(curl "$@" "$CI_API_V4_URL$path")
  [ -s body.json ] || echo null > body.json
  jq -n --arg request "$method /${CI_API_V4_URL#https://*/}$path" --argjson status "$status" --rawfile headers headers.txt --slurpfile body body.json '{
    $request, $status,
    headers: [$headers | split("\r\n")[] | select(test("^[A-Za-z0-9-]+:")) | capture("^(?<key>[^:]+): *(?<value>.*)$")
      | select(.key | ascii_downcase | IN("set-cookie", "x-request-id", "x-gitlab-meta", "cf-ray", "gitlab-lb", "gitlab-sv") | not)]
      | from_entries,
    body: $body[0] }' > "api/$name.json"
  rm -f headers.txt body.json
  echo "$name: $status"
}

mkdir -p api
project=$(jq -rn '$ENV.CI_PROJECT_PATH | @uri')
notes=/projects/$CI_PROJECT_ID/merge_requests/$MR_IID/notes

if [ -n "${RECORD_API_TOKEN:-}" ]; then
  token="PRIVATE-TOKEN: $RECORD_API_TOKEN"
  rec project GET "/projects/$project" "$token"
  rec user GET /user "$token"
  rec note-created POST "$notes" "$token" '{"body":"<!-- xping:check -->\nfirst"}'
  rec note-updated PUT "$notes/$(jq .body.id api/note-created.json)" "$token" '{"body":"<!-- xping:check -->\nedited"}'
  rec notes GET "$notes?per_page=100&order_by=created_at&sort=desc&page=1" "$token"
  rec job-token-note POST "$notes" "JOB-TOKEN: $CI_JOB_TOKEN" '{"body":"job token"}'
  rec unauthenticated GET "/projects/$(jq -rn '$ENV.PRIVATE_PROJECT | @uri')" ""
elif [ -n "${RECORD_READ_API_TOKEN:-}" ]; then
  rec notes-forbidden POST "$notes" "PRIVATE-TOKEN: $RECORD_READ_API_TOKEN" '{"body":"<!-- xping:check -->\nforbidden"}'
else
  echo "neither RECORD_API_TOKEN nor RECORD_READ_API_TOKEN is set" >&2
  exit 1
fi
