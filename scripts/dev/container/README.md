# Container development runner

`runner.sh` builds and tests a Core checkout in disposable containers from a Linux workstation (verified on Debian 13
under WSL 2), with run-owned SQL Server and SFTP fixtures. Nothing is compiled or tested on the host.

- **Local iteration** (`local`, `rerun`): build and run focused tests in any checkout, edits included. Every record says
  `mode: local-iteration`, `evidence: false`. It is never evidence.
- **Verification** (`verify`): the CI-equivalent `solution` or `browser` suite on a clean checkout at a named commit and
  tree. It refuses anything else and is the only mode whose records say `evidence: true`.

Neither mode changes the developer's files: the runner never runs `git reset`, `clean`, `checkout`, `stash`, `restore`
or `switch`.

## Requirements

On the host: bash, git, coreutils, `flock` and the Docker CLI with a Linux engine. No .NET SDK, PowerShell or other
tools. The engine needs network access the first time, to pull the pinned images and the Ubuntu snapshot packages.

## Daily use

```bash
# Focused tests in your checkout (current edits included). --project is required with --filter.
scripts/dev/container/runner.sh local --run my-change --checkout ~/src/core \
  --project tests/Apperture.UnitTests/Apperture.UnitTests.csproj --filter 'FullyQualifiedName~AccountProfileServiceTests'

# Repeat in the same run (same checkout and HOME); change the filter or skip the build.
scripts/dev/container/runner.sh rerun --run my-change --no-build
scripts/dev/container/runner.sh rerun --run my-change --filter 'FullyQualifiedName~SkiaProfileImageNormalizerTests'
```

Options of `local`: `--fixtures` starts run-owned SQL Server and SFTP for SQL-backed tests; `--honesty` runs
`scripts/dev/Test-SqlExecutionHonesty.ps1` (Release, clean tracked tree, as the script requires); `--browser` runs
BrowserTests in the pinned Playwright image with run-owned SQL; `--configuration Release|Debug` (default Release);
`--no-build`. `rerun` takes only `--filter`, `--project`, `--no-build` and `--verdict-out`. An option a command does
not take is refused, never ignored.

Use a separate clone for `--browser` runs: the Playwright image carries its own SDK and would share `bin/` and `obj/`
with runner-image builds otherwise (CI also builds the browser suite separately).

## Verification

```bash
git clone --no-checkout https://github.com/Intechral-Solutions/Apperture-Core.git ~/verify/core
git -C ~/verify/core checkout --detach <commit>
scripts/dev/container/runner.sh verify --run verify-<short-commit> --checkout ~/verify/core \
  --commit <commit> --tree <tree> --suite solution --verdict-out ~/verify/verdict.json
```

`verify` refuses (exit 2, nothing started) when HEAD or the tree differ from `--commit`/`--tree`, when any tracked file
changed, any untracked file exists or any file is hidden from `git status` (assume-unchanged, skip-worktree, sparse
checkout), when `.git` is not a folder (worktree) or the clone borrows objects, or when any ignored file exists, build
output included: verify needs a fresh clone. `solution` runs restore,
Release build, the SQL execution honesty check, then `dotnet test Apperture.slnx` against fresh fixtures, and requires
one result file per test project in `Apperture.slnx`, none empty. `browser` mirrors CI's browser-security job. After the
run the checkout must still be the same commit and tree with no tracked change, hidden entry or new untracked file (a
file edited and restored during the run is not detected). A verification run cannot be repeated:
a retry needs a new run ID, so the first result stands.

## Exit codes and verdict

| Code | Verdict | Meaning |
|---|---|---|
| 0 | pass | Everything ran, every executed test passed, records complete, output clean, cleanup complete |
| 1 | fail | Tests failed or none executed, honesty failed, output safety failed, or the source changed during the run |
| 2 | refused | Bad arguments or inputs; nothing was started |
| 3 | error | Image, fixture, timeout, evidence or cleanup problem; the result cannot be trusted |
| 129, 130, 143 | interrupted | SIGHUP (closed terminal or session), SIGINT or SIGTERM; the run's resources were torn down |

The first failure decides the code; later problems (a failed cleanup, for example) are added to `reasons` but never
replace it. A clean run whose cleanup fails exits 3. A fixture that stopped during the run, was killed at teardown
(exit other than 0 or 143), ran out of memory or disappeared fails the attempt with `fixture-abnormal-exit` (exit 3,
unless an earlier failure already set the code): such a run is never a pass. Test steps are judged on the exit code and
the TRX files together, with the rules of `scripts/ci/test.ps1`. `verdict.json` always repeats the exit code;
`--verdict-out <file>` copies it (refusals included) to a path you choose.

The result of an attempt is its `verdict.json` and the process exit code together: trust it only when they agree. A
terminal or output pipe that goes away (a closed window, a lost session, a reader that exits) does not change it: the
lost terminal lines are dropped and the records are written as usual. A run ledger (`attempts.jsonl`) that cannot be
written makes the attempt an error (exit 3). If finalizing stops on any other failed command, it is not started again:
the runner says so (when it still can) and exits with the first failure's code or 3, and whatever records the attempt
left are incomplete and not a result. `--verdict-out` is written only at the end of a completed attempt, and a killed
run can leave an older file in place: give it a new path for every attempt.

## Workspace and records

Each run has `~/.local/state/apperture-runner/runs/<run-id>/` (or `$APPERTURE_RUNNER_HOME/runs/<run-id>/`, which must
be on a Linux filesystem): its own HOME, credentials (`state/*.env`, mode 600, deleted at teardown), a
`lock`, `run.env`, `attempts.jsonl` and one folder per attempt. Run IDs are 1-32 characters of `a-z0-9` with single
hyphens; a new run refuses an existing workspace or any Docker resource of that run. Docker names are
`apperture-runner-<run-id>--…` with the label `io.apperture.runner.run=<run-id>`.

`attempts/<n>/evidence/` holds `attempt.json` (run, attempt, mode, revision and working-state hash, runner file hashes,
image identities, fixtures, steps with log hashes and timings, test counts, honesty, output safety, cleanup, verdict),
`verdict.json`, `runner-files.sha256`, `toolchain-runner.txt`, `trx-summary.json` (with skipped and failed test
names), `honesty.json` and `SHA256SUMS`. An independent check in a container validates them. `logs/` and `results/`
keep the step logs and TRX files. Every attempt passes a random canary to the tests; a file under `logs/`, `results/`
or `evidence/` that holds the canary or a run password in its content or its path moves to `quarantine/`, a folder
named after one is removed, and the attempt fails. The record lists them with the value shown as `[withheld]`, as do
terminal lines and cleanup diagnostics (also of `teardown` while the run's secret list remains); reasons that would
quote a secret are withheld. If `attempt.json` itself would hold one, it is withheld for good: `verdict.json` names no
attempt record, `check.kv` is withdrawn and `SHA256SUMS` covers only the files present. The terminal shows the runner's
own lines, and the last 25 test-log lines after a failed local run with clean output.

`localImageId` in the records is the engine's local image ID (with the containerd image store, a manifest or index
digest). It is not a registry digest: `registryDigest` stays `null` until the image is published.

## Teardown and recovery

The runner tears down at the end of every attempt, on failure and on SIGHUP, SIGINT or SIGTERM: it stops the run's containers
gracefully, removes them and the run network, and deletes the credential files, the run's HOME and a verification's
packages. Results, logs and records stay. After a crash or a kill that no handler sees, `teardown` does the same.
A HOME or package folder that cannot be removed is a warning, not an incomplete cleanup.
It acts only on resources that carry both the run label and the run name prefix. If cleanup is incomplete it says so, with the commands to inspect. Then:

```bash
scripts/dev/container/runner.sh teardown --run <run-id>   # safe to repeat; exit 0 when nothing of the run remains
scripts/dev/container/runner.sh status --run <run-id>
```

A container of another owner attached to the run network makes the network removal fail; disconnect it
(`docker network disconnect apperture-runner-<run-id>--net <container>`) and run `teardown` again. An interrupt is
handled when the current Docker call returns (up to about 90 s during fixture probes). Bash ignores SIGINT for jobs
started with `&` from a script; send SIGTERM to such a runner.

## The runner image

The runner builds `image/Dockerfile` on every attempt (`--provenance=false --sbom=false --iidfile`; the build cache makes
it quick) and runs every step from the resulting image ID, never a tag. The image is `RUNNER_BASE_IMAGE` (the SDK image
that matched hosted CI: SDK 10.0.404, runtime 10.0.15, PowerShell 7.6) plus exactly `image/packages.lock` (`libfontconfig1`
for SkiaSharp and its closure). `image/install-locked.sh` installs them from the Ubuntu archive snapshot
`RUNNER_UBUNTU_SNAPSHOT` and from nothing else: it fails unless every apt index came from
`snapshot.ubuntu.com/ubuntu/<snapshot>/`, none is dated after the snapshot, the added packages equal the lock and no
base package changed. The image records the snapshot and closure, and every attempt checks them, the image's input
label (hash of every file in `image/` and both pins) and the installed versions before any step runs. A failed or stale
build fails the attempt (exit 3). The browser, SQL Server and SFTP images are pinned by digest in `runner.conf` and
pulled by digest when missing.

### Updating a pin

1. Change the digest or snapshot in `runner.conf`.
2. Resolve the closure in a disposable container from the base image:
   `docker run --rm <RUNNER_BASE_IMAGE> bash -c 'sed -i "s#^URIs: http://\(archive\|security\).ubuntu.com/ubuntu/#URIs: https://snapshot.ubuntu.com/ubuntu/<snapshot>/#" /etc/apt/sources.list.d/ubuntu.sources && apt-get update -q && apt-get install -s --no-install-recommends libfontconfig1 | grep ^Inst'`
3. Write the `Inst` lines as `package=version` in `image/packages.lock`.
4. Run the self-test, then a focused run of the profile-image classes (`AccountProfileServiceTests`,
   `SkiaProfileImageNormalizerTests`, `ManagementHostAccountProfileHttpTests` with `--fixtures`) and one full
   `verify --suite solution`.

`BROWSER_IMAGE_TAG` must name the `Microsoft.Playwright` version in `Directory.Packages.props`
(`v<version>-noble`); the runner refuses a checkout that pins another. A rebuilt image or a changed platform needs fresh
evidence.

## Self-test

```bash
scripts/dev/container/tests/run-selftest.sh [--keep <dir>] [case-name-substring]
```

It runs `tests/selftest.sh` in a disposable container from `RUNNER_BASE_IMAGE` with no network, a read-only root and no
Docker socket, against `tests/fake-docker` (a stand-in for the Docker CLI) and synthetic git checkouts. It covers
argument and input refusals, collisions and isolation, test outcomes, verification checks, fixture failures, output
safety, interruption, a closed terminal or output pipe, failed and repeated teardown, abnormal fixture exits, image
staleness, the snapshot installer (against stub apt tools) and the TRX and evidence helpers. Each case checks the exit
code against `verdict.json` and `--verdict-out` and that every JSON record parses.

## Limits

- One run at a time per run ID; several run IDs can run side by side if the machine has the memory (each step container
  may use 10 GB, SQL Server 5 GB; see `runner.conf`).
- Local runs share the packages in `packages/` beside `runs/`, so packages are downloaded only when a version is new. A
  verification starts empty (about 2 minutes of restore). `attempt.json` records which one a run used as `packageCache`.
- Old package versions stay in `packages/` until someone deletes it. That is safe whenever no run is active, and worth
  doing if restores behave oddly after a crash. Build once without `--no-build` afterwards.
- Build outputs stay in the checkout (2 to 4 GB). Delete them, or the clone, when the work on it ends.
- The runner image is local. Publishing it by digest, with provenance, is separate work (registry and authorization).
- Windows-only tests (`[WindowsOnlyFact]`) and opt-in suites skip as they do in CI.
