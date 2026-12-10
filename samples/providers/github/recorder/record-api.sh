# Spec 047 §8: sourced by record-api.yml's steps. rec <name> <method> <path> [body] saves one
# response as <name>.json. The token goes into the request header only, never into a file.
rec() {
  status=$(curl -sS -D headers.txt -o body.json -w '%{http_code}' -X "$2" \
    -H "Accept: application/vnd.github+json" -H "X-GitHub-Api-Version: 2022-11-28" \
    -H "Authorization: Bearer $GH_TOKEN" ${4:+--data "$4"} "$GITHUB_API_URL$3")
  jq -n --arg request "$2 $3" --argjson status "$status" --rawfile headers headers.txt --slurpfile body body.json '{
    $request, $status,
    headers: [$headers | split("\r\n")[] | select(test("^[A-Za-z0-9-]+:")) | capture("^(?<key>[^:]+): *(?<value>.*)$")
      | select(.key | ascii_downcase | IN("set-cookie", "x-github-request-id") | not)] | from_entries,
    body: $body[0] }' > "api/$1.json"
  echo "$1: $status"
}
mkdir -p api
