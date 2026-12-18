#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Checks that the action's verify.sh rejects tampered downloads, each with its own message:
#   tests/tamper.sh <action folder> <version>
# Downloads the real linux-x64 archive of <version>. gh needs GH_TOKEN or a login.
set -euo pipefail

verify="$1/verify.sh"
version=$2
archive="xping-$version-linux-x64.tar.gz"
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/tamper-XXXXXX")
failures=0

sha256() {
  if command -v sha256sum > /dev/null; then sha256sum < "$1"; else shasum -a 256 < "$1"; fi | cut -d ' ' -f 1
}

# A fixture release: a small archive and SHA256SUMS with an unrelated line.
fixture() {
  mkdir "$work/$1"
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
  cp "$work/release/$archive" "$work/release/SHA256SUMS" "$work/$1/"
}

# Changes one byte in the middle of the archive.
flip() {
  local file="$work/$1/$archive" offset byte
  offset=$(( $(wc -c < "$file") / 2 ))
  byte=$(od -An -tu1 -j "$offset" -N 1 "$file" | tr -d ' ')
  # shellcheck disable=SC2059 # the format is the byte, as an octal escape
  printf "\\$(printf '%03o' $(( byte ^ 1 )))" | dd of="$file" bs=1 seek="$offset" conv=notrunc 2> /dev/null
}

# expect <case> <text the error must contain, or "pass">
expect() {
  local code=0 output
  output=$(bash "$verify" "$work/$1" "$archive" "$version" 2>&1) || code=$?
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

# Right checksum, but the release workflow never built it.
fixture never-attested
expect never-attested "has no valid build provenance"

gh release download "v$version" --repo xping-dev/xping --pattern "$archive" --pattern SHA256SUMS --dir "$work/release"

real untouched
expect untouched pass

real flipped
flip flipped
expect flipped "does not match SHA256SUMS"

real flipped-and-rehashed
flip flipped-and-rehashed
echo "$(sha256 "$work/flipped-and-rehashed/$archive")  $archive" > "$work/flipped-and-rehashed/SHA256SUMS"
expect flipped-and-rehashed "has no valid build provenance"

rm -rf "$work"
[ "$failures" -eq 0 ]
