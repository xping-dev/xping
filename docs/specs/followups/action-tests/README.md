# xping-dev/action-tests

Tests and lint for [xping-dev/action](https://github.com/xping-dev/action). They live here because a repository listed on the GitHub Marketplace must not contain workflow files.

Both workflows test the SHA pinned in `test.yml`'s `pinned` job. To test another one, for a pull request or before a release, run them by hand with its full commit SHA:

```sh
gh workflow run test.yml --repo xping-dev/action-tests -f action-sha=<sha>
gh workflow run lint.yml --repo xping-dev/action-tests -f action-sha=<sha>
```

A release of the action needs both green for the SHA being tagged.

`tamper.sh <action folder> <version>` also runs locally; it needs an authenticated `gh`.
