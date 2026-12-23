#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Checks that the action's verify.sh rejects tampered downloads, each with its own message:
#   tests/tamper.sh <action folder> <version> [<release folder>]
# Downloads the real linux-x64 archive, SHA256SUMS and provenance bundle of <version>, which needs
# GH_TOKEN or a login; or copies them from <release folder>. verify.sh runs without the token.
set -euo pipefail

verify="$1/verify.sh"
version=$2
archive="xping-$version-linux-x64.tar.gz"
bundle="xping-$version.intoto.jsonl"
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/tamper-XXXXXX")
failures=0

mkdir "$work/release"
if [ -n "${3:-}" ]; then
  cp "$3/$archive" "$3/SHA256SUMS" "$3/$bundle" "$work/release/"
else
  gh release download "v$version" --repo xping-dev/xping \
    --pattern "$archive" --pattern SHA256SUMS --pattern "$bundle" --dir "$work/release"
fi

sha256() {
  if command -v sha256sum > /dev/null; then sha256sum < "$1"; else shasum -a 256 < "$1"; fi | cut -d ' ' -f 1
}

# A fixture release: a small archive, SHA256SUMS with an unrelated line, and the real bundle.
fixture() {
  mkdir "$work/$1"
  cp "$work/release/$bundle" "$work/$1/"
  echo "not xping" > "$work/xping"
  tar -C "$work" -czf "$work/$1/$archive" xping
  {
    printf '%064d  another-file.zip\n' 0
    echo "$(sha256 "$work/$1/$archive")  $archive"
  } > "$work/$1/SHA256SUMS"
}

# A copy of the real release files.
real() {
  mkdir "$work/$1"
  cp "$work/release/$archive" "$work/release/SHA256SUMS" "$work/release/$bundle" "$work/$1/"
}

# Changes one byte in the middle of the archive.
flip() {
  local file="$work/$1/$archive" offset byte
  offset=$(( $(wc -c < "$file") / 2 ))
  byte=$(od -An -tu1 -j "$offset" -N 1 "$file" | tr -d ' ')
  # shellcheck disable=SC2059 # the format is the byte, as an octal escape
  printf "\\$(printf '%03o' $(( byte ^ 1 )))" | dd of="$file" bs=1 seek="$offset" conv=notrunc 2> /dev/null
}

# Changes one character inside the attestation's signature.
forge() {
  local file="$work/$1/$bundle" content head tail char
  content=$(cat "$file")
  head=${content%%'"sig":"'*}'"sig":"'
  tail=${content#*'"sig":"'}
  char=${tail:20:1}
  if [ "$char" = A ]; then char=B; else char=A; fi
  printf '%s%s%s\n' "$head" "${tail:0:20}$char" "${tail:21}" > "$file"
}

# expect <case> <text the error must contain, or "pass">
expect() {
  local code=0 output
  output=$(env -u GH_TOKEN -u GITHUB_TOKEN bash "$verify" "$work/$1" "$archive" "$version" 2>&1) || code=$?
  if [ "$2" = pass ] && [ "$code" -eq 0 ]; then
    echo "ok: $1 passes"
  elif [ "$2" != pass ] && [ "$code" -eq 1 ] && [[ "$output" == *"::error title=xping install::"*"$2"* ]]; then
    echo "ok: $1 fails: $2"
  else
    # Indented, so the runner doesn't read a line of it as a workflow command.
    printf 'FAILED: %s: exit %s, expected: %s\n%s\n' "$1" "$code" "$2" "${output//::/: :}"
    failures=$((failures + 1))
  fi
}

fixture archive-missing
rm "$work/archive-missing/$archive"
expect archive-missing "$archive is missing."

fixture sums-missing
rm "$work/sums-missing/SHA256SUMS"
expect sums-missing "SHA256SUMS is missing."

fixture bundle-missing
rm "$work/bundle-missing/$bundle"
expect bundle-missing "$bundle is missing."

fixture no-line
printf '%064d  another-file.zip\n' 0 > "$work/no-line/SHA256SUMS"
expect no-line "has no single entry"

fixture duplicate-line
echo "$(sha256 "$work/duplicate-line/$archive")  $archive" >> "$work/duplicate-line/SHA256SUMS"
expect duplicate-line "has no single entry"

fixture malformed-digest
echo "abc  $archive" > "$work/malformed-digest/SHA256SUMS"
expect malformed-digest "has no single entry"

fixture wrong-checksum
printf '%064d  %s\n' 0 "$archive" > "$work/wrong-checksum/SHA256SUMS"
expect wrong-checksum "does not match SHA256SUMS"

# Right checksum, but the release workflow never built it: the bundle doesn't name its digest.
fixture never-attested
expect never-attested "has no valid build provenance"

real untouched
expect untouched pass

real flipped
flip flipped
expect flipped "does not match SHA256SUMS"

real flipped-and-rehashed
flip flipped-and-rehashed
echo "$(sha256 "$work/flipped-and-rehashed/$archive")  $archive" > "$work/flipped-and-rehashed/SHA256SUMS"
expect flipped-and-rehashed "has no valid build provenance"

real forged-bundle
forge forged-bundle
expect forged-bundle "has no valid build provenance"

real empty-bundle
: > "$work/empty-bundle/$bundle"
expect empty-bundle "has no valid build provenance"

rm -rf "$work"
[ "$failures" -eq 0 ]
