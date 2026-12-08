#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
# Spec 010 spike, GitLab writer: L1 (project access token over HTTPS) or
# L2 (deploy key over SSH; the variable holds the key base64-encoded on one
# line, so GitLab can mask it).
set -u
case "${HR_CANDIDATE:?}" in
  l1)
    export HR_URL="$CI_SERVER_URL/$CI_PROJECT_PATH.git" HR_AUTH=basic HR_USER=${HR_USER:-oauth2}
    export HR_SECRET="${XPING_HISTORY_TOKEN:-}"
    if [ "${HR_AUTH_FORM:-}" = bearer ]; then export HR_AUTH=bearer; fi
    ;;
  l2)
    export HR_URL="git@${CI_SERVER_HOST}:$CI_PROJECT_PATH.git" HR_AUTH=ssh
    HR_SSH_KEY=$(printf '%s' "${XPING_HISTORY_SSH_KEY:-}" | base64 -d)
    export HR_SSH_KEY
    ;;
  *) echo "unknown HR_CANDIDATE" >&2; exit 64 ;;
esac
if [ -z "${HR_SECRET:-}${HR_SSH_KEY:-}" ]; then echo "RESULT ${HR_CHECK:-?} no-credential"; exit 0; fi
bash scripts/hr.sh "${HR_ACTION:?}"
