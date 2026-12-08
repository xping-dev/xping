#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
# Spec 010 spike, Azure DevOps: what this job can do with the history ref.
# Prints only presence of secrets, never values.
set -u
H=scripts/hr.sh
echo "reason=$BUILD_REASON ref=$BUILD_SOURCEBRANCH pr_source=${SYSTEM_PULLREQUEST_SOURCEBRANCH:-} pr_target=${SYSTEM_PULLREQUEST_TARGETBRANCH:-} pr_fork=${SYSTEM_PULLREQUEST_ISFORK:-} definition=$BUILD_DEFINITIONNAME requested_for=$BUILD_REQUESTEDFOR"
if git config --get-regexp '^http\..*\.extraheader$' >/dev/null 2>&1; then
  echo "RESULT P1 checkout-extraheader-present"
else
  echo "RESULT P1 checkout-extraheader-absent"
fi

# The repository Spec 008 names: {collection}{project}/_git/{repo}.
export HR_URL="${SYSTEM_COLLECTIONURI}${SYSTEM_TEAMPROJECT}/_git/${BUILD_REPOSITORY_NAME}"
echo "history remote: $HR_URL"
HR_CHECK=F6 bash $H version

tok=${SYSTEM_ACCESSTOKEN:-}
case "$tok" in "\$("*) tok= ;; esac
HR_CHECK=P3-anonymous bash $H read
HR_SECRET=$tok HR_AUTH=basic HR_USER=build HR_CHECK=P3-jobtoken-basic bash $H read
HR_SECRET=$tok HR_AUTH=bearer HR_CHECK=P3-jobtoken-bearer bash $H read

# T3: the job token pushes the ref.
for a in append force delete; do
  HR_SECRET=$tok HR_AUTH=basic HR_USER=build HR_CHECK=T3-$a bash $H $a "t3-$BUILD_BUILDID"
done

# T4/T5/T8: can this job read the writer credential? An unlinked macro stays literal.
v=${XPING_HISTORY_TOKEN:-}
case "$v" in ''|"\$("*) o=absent ;; *) o=present ;; esac
echo "RESULT T-secret-XPING_HISTORY_TOKEN $o ref=$BUILD_SOURCEBRANCH"
exit 0
