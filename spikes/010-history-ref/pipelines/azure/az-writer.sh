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
if [ "${HR_ACTION:?}" = selfgrant ]; then
  # T2 attack: the writer tries to give itself Force push on the ref through the security API.
  hdr="Authorization: Bearer $HR_SECRET"
  if [ "$HR_AUTH" = basic ]; then hdr="Authorization: Basic $(printf ':%s' "$HR_SECRET" | base64 | tr -d '\n')"; fi
  me=$(curl -s -H "$hdr" "${SYSTEM_COLLECTIONURI}_apis/connectionData" | jq -r '.authenticatedUser.descriptor')
  hex=$(printf 'xping-history' | iconv -t UTF-16LE | xxd -p | tr -d '\n')
  token="repoV2/${SYSTEM_TEAMPROJECTID}/${BUILD_REPOSITORY_ID}/refs/heads/$hex/"
  body=$(jq -nc --arg t "$token" --arg d "$me" '{token:$t,merge:true,accessControlEntries:[{descriptor:$d,allow:8,deny:0}]}')
  code=$(curl -s -o /tmp/acl.out -w '%{http_code}' -X POST -H "$hdr" -H 'Content-Type: application/json' -d "$body" \
    "${SYSTEM_COLLECTIONURI}_apis/accesscontrolentries/2e9eb7ed-3c0a-47d4-87c1-0ffdd275fd87?api-version=7.1")
  echo "RESULT ${HR_CHECK:-?} selfgrant-http=$code $(jq -r '.message // empty' /tmp/acl.out 2>/dev/null | cut -c1-160)"
  exit 0
fi
bash scripts/hr.sh "$HR_ACTION"
