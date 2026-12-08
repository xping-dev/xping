#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) Xping
# Spec 010 spike, GitLab: what this job can do with the history ref.
# Prints only presence of secrets, never values.
set -u
H=scripts/hr.sh
echo "source=$CI_PIPELINE_SOURCE ref=$CI_COMMIT_REF_NAME protected=${CI_COMMIT_REF_PROTECTED:-} project=$CI_PROJECT_PATH mr_target=${CI_MERGE_REQUEST_PROJECT_PATH:-} mr_source=${CI_MERGE_REQUEST_SOURCE_PROJECT_PATH:-} user=$GITLAB_USER_LOGIN"
case "$(git remote get-url origin)" in
  *gitlab-ci-token:*@*) echo "RESULT P1 job-token-in-origin-url" ;;
  *) echo "RESULT P1 no-token-in-origin-url" ;;
esac

# The repository Spec 008 names: the MR's target project, else this one.
target=${CI_MERGE_REQUEST_PROJECT_PATH:-$CI_PROJECT_PATH}
export HR_URL="$CI_SERVER_URL/$target.git"
echo "history remote: $HR_URL"
HR_CHECK=F6 bash $H version

HR_CHECK=P3-anonymous bash $H read
for user in gitlab-ci-token oauth2 xping; do
  HR_SECRET=$CI_JOB_TOKEN HR_AUTH=basic HR_USER=$user HR_CHECK=P3-jobtoken-basic-$user bash $H read
done
HR_SECRET=$CI_JOB_TOKEN HR_AUTH=bearer HR_CHECK=P3-jobtoken-bearer bash $H read

# T3: the job token pushes the ref.
for a in append force delete; do
  HR_SECRET=$CI_JOB_TOKEN HR_AUTH=basic HR_USER=gitlab-ci-token HR_CHECK=T3-$a bash $H $a "t3-$CI_JOB_ID"
done

# T4/T5/T6/T8: can this job read the writer credential?
for v in XPING_HISTORY_TOKEN XPING_HISTORY_SSH_KEY; do
  if [ -n "${!v:-}" ]; then o=present; else o=absent; fi
  echo "RESULT T-secret-$v $o ref=$CI_COMMIT_REF_NAME protected=${CI_COMMIT_REF_PROTECTED:-}"
done

# T9: can the job token post an MR note?
if [ -n "${CI_MERGE_REQUEST_IID:-}" ]; then
  code=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "JOB-TOKEN: $CI_JOB_TOKEN" \
    --data-urlencode "body=Spec 010 T9: note posted with CI_JOB_TOKEN (job $CI_JOB_ID)" \
    "$CI_API_V4_URL/projects/$CI_MERGE_REQUEST_PROJECT_ID/merge_requests/$CI_MERGE_REQUEST_IID/notes")
  echo "RESULT T9 http=$code"
fi
exit 0
