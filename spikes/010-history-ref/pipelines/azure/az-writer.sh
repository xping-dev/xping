#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
# Spec 010 spike, Azure DevOps writer: A1 (service user's PAT) or A2 (Entra
# service principal token from the AzureCLI task's workload identity login).
set -u
export HR_URL="${SYSTEM_COLLECTIONURI}${SYSTEM_TEAMPROJECT}/_git/${BUILD_REPOSITORY_NAME}"
case "${HR_CANDIDATE:?}" in
  a1)
    v=${XPING_HISTORY_TOKEN:-}
    case "$v" in "\$("*) v= ;; esac
    export HR_AUTH=basic HR_USER=xping HR_SECRET=$v
    ;;
  a2)
    # 499b84ac-… is Azure DevOps' resource ID.
    t=$(az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv 2>/dev/null)
    if [ -n "$t" ]; then echo "##vso[task.setvariable variable=hr_a2;issecret=true]$t"; fi
    export HR_AUTH=bearer HR_SECRET=$t
    ;;
  *) echo "unknown HR_CANDIDATE" >&2; exit 64 ;;
esac
if [ -z "${HR_SECRET:-}" ]; then echo "RESULT ${HR_CHECK:-?} no-credential"; exit 0; fi
bash scripts/hr.sh "${HR_ACTION:?}"
