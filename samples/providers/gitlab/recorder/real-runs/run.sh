#!/usr/bin/env bash
# Spec 049 §10: runs one xping command and keeps what the checks read in out/<id>.*: the pipeline's
# kind, the clone depth before and after, the remote URL without credentials, the output and the
# exit code. The step itself always succeeds, so later steps and the artifacts still run.
set -u
id=$1
shift
mkdir -p out
env | grep -E '^(CI_PIPELINE_SOURCE|CI_MERGE_REQUEST_EVENT_TYPE|CI_MERGE_REQUEST_IID|CI_COMMIT_SHA|CI_MERGE_REQUEST_DIFF_BASE_SHA|CI_MERGE_REQUEST_SOURCE_BRANCH_SHA|CI_MERGE_REQUEST_TARGET_BRANCH_SHA|CI_PROJECT_PATH|CI_MERGE_REQUEST_PROJECT_PATH|CI_MERGE_REQUEST_SOURCE_PROJECT_PATH|CI_JOB_NAME|GIT_DEPTH|FF_GIT_URLS_WITHOUT_TOKENS)=' | sort > "out/$id.env"
{ git rev-list --count HEAD; git rev-parse --is-shallow-repository; } > "out/$id.depth-before" 2>&1
git remote get-url origin | sed -E 's#//[^@/]*@#//<credentials>@#' > "out/$id.origin"
git config --get-regexp '^credential' | sed -E 's/(token|password)[^ ]*/<redacted>/Ig' > "out/$id.credential" || true
start=$(date +%s%N)
"$@" > "out/$id.stdout" 2> "out/$id.stderr"
code=$?
echo "exit=$code ms=$(( ($(date +%s%N) - start) / 1000000 ))" > "out/$id.exit"
{ git rev-list --count HEAD; git rev-parse --is-shallow-repository; } > "out/$id.depth-after" 2>&1
cat "out/$id.stdout"
cat "out/$id.stderr" >&2
cat "out/$id.exit"
