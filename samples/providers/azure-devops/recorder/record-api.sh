# shellcheck shell=bash
# Spec 048 §8: sourced by record-api.yml's steps. rec <name> <method> <path> [body] saves one
# response as api/<name>.json; <path> is relative to the collection. The token goes into the request
# header only, never into a file; without AZP_TOKEN the request carries none.
rec() {
  status=$(curl -sS -D headers.txt -o body.txt -w '%{http_code}' -X "$2" \
    -H 'Accept: application/json' ${AZP_TOKEN:+-H "Authorization: Bearer $AZP_TOKEN"} \
    ${4:+-H 'Content-Type: application/json' --data "$4"} "${SYSTEM_COLLECTIONURI%/}/$3")
  collection=${SYSTEM_COLLECTIONURI#*://*/}
  jq -n --arg request "$2 /${collection%/}/$3" --argjson status "$status" --rawfile headers headers.txt --rawfile body body.txt '{
    $request, $status,
    headers: [$headers | split("\r\n")[] | select(test("^[A-Za-z0-9-]+:")) | capture("^(?<key>[^:]+): *(?<value>.*)$")
      | select(.key | ascii_downcase | IN("set-cookie", "activityid", "x-tfs-session", "x-tfs-processid", "x-vss-e2eid",
          "x-vss-senderdeploymentid", "x-msedge-ref", "request-context", "x-vss-userdata") | not)] | from_entries,
    body: ($body | try fromjson catch $body) }' > "api/$1.json"
  echo "$1: $status"
}
mkdir -p api
