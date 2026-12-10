# FU-006-0001: Spec 010 S1 and S2 again, on the new format

Run 2026-12-10; the results are in Spec 010 §11.5 and `fu006-*.json`.

Phase 2's `xping-spike` orgs were deleted after Spec 010, so this uses one fresh private repo per provider, all named `xping-history-spike`. They need no branch protection: only reads and sizes are measured. Every command runs on the Mac, in one terminal.

- **The history**: `/Users/adrian/Dev/xping/fu006-history/history.git`, generated 2026-12-08 with the format after FU-006-0001. Tip `771336e1faf5ebbe34c26bc0a72943a660b6fcad`, 8 131 commits, 863.3 MB after the repack. The tip is a Monday, with that day's 30 runs pending.
- **The test repo's `main`**: `/Users/adrian/Dev/xping/fu006-history/measure-repo`, made from `pipelines/fu006/` and `scripts/measure.sh`. `measure.sh m4` does `check`'s read in two requests, as Spec 026 phase 3.
- **One run per provider**: 20 jobs (M1–M5), then one job that reads 20 times in a row (M4 alone).

The bars (Spec 010 §9.3): **S1** M4 p95 ≤ 3 s (raised to 5 s after this run) and ≤ 20 MB on each provider; **S2** M1 growth ≤ 1 GB (`M1.full` minus `M1.base` bytes).

## 0. Terminal setup

```sh
unset GITHUB_TOKEN GH_TOKEN      # else gh acts as adrian-xping
MAIN=/Users/adrian/Dev/xping/fu006-history/measure-repo
HIST=/Users/adrian/Dev/xping/fu006-history/history.git
COLLECT=/Users/adrian/Dev/xping/xping-fu006/spikes/010-history-ref/scripts/collect.sh
```

## 1. GitHub

```sh
gh repo create xping-admin/xping-history-spike --private
U=https://github.com/xping-admin/xping-history-spike.git
git -C $MAIN push $U main
git -C $HIST push $U xping-history
gh workflow run measure -R xping-admin/xping-history-spike
gh run list -R xping-admin/xping-history-spike
```

After a big push GitHub may hold Actions events for ~25 min. If the run fails with `startup_failure` or stays queued, wait and repeat `gh workflow run`. When it has finished: `$COLLECT github <run id>`.

## 2. GitLab

```sh
glab api -X POST projects -f name=xping-history-spike -f visibility=private
U=https://gitlab.com/xping-admin/xping-history-spike.git
glgit() { git -c credential.helper= -c credential.helper='!glab auth git-credential' "$@"; }
glgit -C $MAIN push $U main
glgit -C $HIST push $U xping-history
glab ci run -R xping-admin/xping-history-spike -b main
```

When it has finished: `$COLLECT gitlab <pipeline id>`.

## 3. Azure DevOps (the existing `xping-dev` org, a new project)

```sh
A="--org https://dev.azure.com/xping-dev --project xping-history-spike"
az devops project create --org https://dev.azure.com/xping-dev --name xping-history-spike --visibility private
U=https://dev.azure.com/xping-dev/xping-history-spike/_git/xping-history-spike
TOKEN=$(az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv)
ado() { git -c http.extraHeader="Authorization: Bearer $TOKEN" "$@"; }
ado -C $MAIN push $U main
ado -C $HIST push $U xping-history
az pipelines create ${=A} --name measure --repository xping-history-spike --repository-type tfsgit --branch main --yml-path azure-pipelines.yml --skip-first-run true
az pipelines run ${=A} --name measure --branch main --query id   # the build id
```

`${=A}` is zsh's word splitting. The free tier runs one job at a time. When it has finished: `$COLLECT azure <build id>`.

## 4. Results

`collect.sh` should print 20 and 20 for each provider. The logs land in `/Users/adrian/Dev/xping/fu006-history/logs/<provider>/`. From them `scripts/aggregate.py` writes `fu006-<provider>.json`, and the numbers go into Spec 010 §11.5 and Spec 006 §12.1.

Delete the three repos only after that.
