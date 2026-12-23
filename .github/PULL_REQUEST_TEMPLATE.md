<!--
One logical change per pull request (per commit inside it). If this changes behavior,
the README's matching section moves with it — docs and code disagreeing is a bug.
-->

## What changed and why

## Checklist

- [ ] `./verify.ps1` passes locally (format gate, Release build, unit tests)
- [ ] Behavior change → engine tests added/updated; oracle stays green
- [ ] Behavior change → README section updated in this PR
- [ ] Commit messages are conventional (`fix:`, `feat:`, `perf:`, …); breaking changes flagged (`feat!:`) with a migration note for the changelog
- [ ] No suppression or `#pragma` without a reason line
