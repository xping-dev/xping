#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
#
# Installs one verified xping release (Spec 056 §4 in xping-dev/xping).
# Reads VERSION and GH_TOKEN, and the runner's RUNNER_OS, RUNNER_ARCH, RUNNER_TEMP, GITHUB_PATH and GITHUB_OUTPUT.
# Works with bash 3.2, the version macOS ships.
set -euo pipefail
export LC_ALL=C   # [0-9A-Za-z] must mean ASCII

# The first gh with every flag verify.sh uses and no known security bug in the commands used here.
min_gh=2.102.0

fail() {
  echo "::error title=xping install::$1" >&2
  exit 1
}

# An annotation ends at a line break, and % starts an escape.
escape() {
  local text=$1
  text=${text//\%/%25}
  text=${text//$'\r'/%0D}
  text=${text//$'\n'/%0A}
  printf '%s' "$text"
}

gh_is_supported() {
  local have major minor patch
  command -v gh > /dev/null || return 1
  have=$(gh --version) || return 1
  [[ "$have" =~ ^gh\ version\ ([0-9]+)\.([0-9]+)\.([0-9]+) ]] || return 1
  major=${BASH_REMATCH[1]} minor=${BASH_REMATCH[2]} patch=${BASH_REMATCH[3]}
  local IFS=.
  # shellcheck disable=SC2086 # split on the dots
  set -- $min_gh
  (( major != $1 )) && return $(( major < $1 ))
  (( minor != $2 )) && return $(( minor < $2 ))
  return $(( patch < $3 ))
}

here=$(dirname "${BASH_SOURCE[0]}")

# 1. Inputs and tools. The value is not echoed: it could hold a workflow command.
if ! [[ "${VERSION:-}" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  fail "version must be an exact Xping version such as 2.0.0; there is no 'latest'."
fi

# The token is the job's: it goes only to the job's own GitHub. github.com releases can't be installed from GHES or GHE.com.
if [ "${GITHUB_SERVER_URL:-}" != https://github.com ]; then
  fail "This action installs only in jobs on github.com. On GitHub Enterprise, install Xping by hand: https://github.com/xping-dev/xping/blob/main/docs/reference/verifying-releases.md"
fi

binary=xping
case "$RUNNER_OS/$RUNNER_ARCH" in
  Linux/X64)   archive="xping-$VERSION-linux-x64.tar.gz" ;;
  Linux/ARM64) archive="xping-$VERSION-linux-arm64.tar.gz" ;;
  macOS/ARM64) archive="xping-$VERSION-osx-arm64.tar.gz" ;;
  Windows/X64) archive="xping-$VERSION-win-x64.zip"; binary=xping.exe ;;
  *) fail "No Xping build for $RUNNER_OS/$RUNNER_ARCH. Builds: Linux X64, Linux ARM64, Windows X64, macOS ARM64." ;;
esac

# 2. Fresh folder, gh's own state included. It comes before gh's version check, so gh never uses the runner's home.
temp=$RUNNER_TEMP
if [ "$RUNNER_OS" = Windows ]; then
  temp=$(cygpath -m "$temp")   # D:/a/_temp: understood by bash, gh and pwsh alike
fi
folder=$(mktemp -d "$temp/xping-XXXXXX")
mkdir "$folder/bin"
export GH_CONFIG_DIR="$folder/gh/config"
export XDG_CONFIG_HOME="$folder/gh/xdg-config"
export XDG_CACHE_HOME="$folder/gh/cache"
export XDG_STATE_HOME="$folder/gh/state"
export GH_HOST=github.com
export GH_TELEMETRY=false
export GH_NO_UPDATE_NOTIFIER=1
unset GH_REPO GH_DEBUG DEBUG GITHUB_TOKEN GH_ENTERPRISE_TOKEN GITHUB_ENTERPRISE_TOKEN

if ! gh_is_supported; then
  fail "The GitHub CLI (gh) $min_gh or later is needed to verify the download; it is preinstalled on GitHub-hosted runners."
fi

# 3. Download. gh succeeds when one pattern matched; verify.sh checks that all three files are there.
bundle="xping-$VERSION.intoto.jsonl"
if ! message=$(gh release download "v$VERSION" --repo xping-dev/xping \
    --pattern "$archive" --pattern SHA256SUMS --pattern "$bundle" --dir "$folder" 2>&1); then
  fail "Could not download $archive, SHA256SUMS and $bundle from the v$VERSION release of xping-dev/xping: $(escape "$message")"
fi
unset GH_TOKEN   # the download is the only call that uses it; provenance is checked against the bundle

# 4 and 5. Checksum, then provenance. Nothing from the archive is used before both pass.
digest=$(bash "$here/verify.sh" "$folder" "$archive" "$VERSION")

# 6. Extract the binary and nothing else.
extracted=true
if [ "$RUNNER_OS" = Windows ]; then
  # shellcheck disable=SC2016 # PowerShell's variables, not bash's
  ARCHIVE="$folder/$archive" ENTRY="$binary" DEST="$folder/bin/$binary" pwsh -NoProfile -NonInteractive -Command '
    $ErrorActionPreference = "Stop"
    $zip = [IO.Compression.ZipFile]::OpenRead($env:ARCHIVE)
    try {
      $entry = $zip.GetEntry($env:ENTRY)
      if ($null -eq $entry) { exit 1 }
      [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $env:DEST)
    } finally { $zip.Dispose() }' >&2 || extracted=false
else
  tar -xzf "$folder/$archive" -C "$folder/bin" "$binary" >&2 || extracted=false
fi
if [ "$extracted" = false ] || ! [ -f "$folder/bin/$binary" ]; then
  fail "$archive has no $binary entry."
fi

# 7. Self-check: the binary runs on this runner and is the version asked for.
# .NET may unpack native libraries when the binary starts; keep them in the fresh folder too.
code=0
reported=$(DOTNET_BUNDLE_EXTRACT_BASE_DIR="$folder/dotnet" "$folder/bin/$binary" --version) || code=$?
reported=${reported%$'\r'}
if [ "$code" -ne 0 ] || [ "$reported" != "$VERSION" ]; then
  printf 'xping --version exited with %s and printed:\n%s\n' "$code" "$reported" >&2
  fail "The installed xping did not report version $VERSION; its output is in the log above. On Linux, Xping needs glibc; Alpine containers are not supported."
fi

# 8. Publish.
bin="$folder/bin"
if [ "$RUNNER_OS" = Windows ]; then
  bin=$(cygpath -w "$bin")
fi
echo "$bin" >> "$GITHUB_PATH"
{
  echo "version=$VERSION"
  echo "path=$bin"
} >> "$GITHUB_OUTPUT"
echo "xping $VERSION installed and verified ($archive, sha256 $digest)"
