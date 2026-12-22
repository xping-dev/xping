#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Verifies a downloaded xping release archive (Spec 056 §4 steps 3 to 5 in xping-dev/xping):
#   verify.sh <folder> <archive> <version>
# <folder> holds <archive>, SHA256SUMS and the provenance bundle xping-<version>.intoto.jsonl.
# Needs no token: gh verifies against the bundle on disk and makes no API call.
# Prints the archive's SHA-256 on stdout. Everything else goes to stderr.
set -euo pipefail

folder=$1
archive=$2
version=$3

fail() {
  echo "::error title=xping install::$1" >&2
  exit 1
}

bundle="xping-$version.intoto.jsonl"

# 3. All three files arrived.
for file in "$archive" SHA256SUMS "$bundle"; do
  if ! [ -f "$folder/$file" ]; then
    fail "Could not download $archive, SHA256SUMS and $bundle from the v$version release of xping-dev/xping: $file is missing."
  fi
done

# 4. Checksum: exactly one line names the archive, and its digest is the archive's.
entries=0
expected=
while IFS= read -r line || [ -n "$line" ]; do
  if [ "${line#*  }" = "$archive" ]; then
    entries=$((entries + 1))
    expected=${line%%  *}
  fi
done < "$folder/SHA256SUMS"
if [ "$entries" -ne 1 ] || ! [[ "$expected" =~ ^[0-9a-f]{64}$ ]]; then
  fail "SHA256SUMS of v$version has no single entry for $archive. The release is malformed; report it at https://github.com/xping-dev/xping/issues."
fi

if command -v sha256sum > /dev/null; then
  actual=$(sha256sum < "$folder/$archive")
else
  actual=$(shasum -a 256 < "$folder/$archive")
fi
actual=${actual%% *}
if [ "$actual" != "$expected" ]; then
  fail "$archive does not match SHA256SUMS of v$version; the download is corrupt. Re-run the job."
fi

# 5. Provenance, the proof of origin: built by release.yml, at this tag, on a GitHub-hosted runner.
if ! gh attestation verify "$folder/$archive" \
    --bundle "$folder/$bundle" \
    --repo xping-dev/xping \
    --cert-identity "https://github.com/xping-dev/xping/.github/workflows/release.yml@refs/tags/v$version" \
    --cert-oidc-issuer https://token.actions.githubusercontent.com \
    --source-ref "refs/tags/v$version" \
    --deny-self-hosted-runners >&2; then
  fail "$archive has no valid build provenance from xping-dev/xping's release workflow at v$version. Do not use it; report it at https://github.com/xping-dev/xping/security."
fi

echo "$actual"
