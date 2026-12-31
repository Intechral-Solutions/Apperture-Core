# SDK-8.2b: time limits, cancel and clean shutdown

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 7 |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.7. The owner added the limit per integration on 2026-12-29 |
| How it works | [Start request claims](../../current-architecture-tracking.md#start-request-claims-current-baseline). For module authors: [Time limits](../../../05-modules/module-authoring-guide.md#time-limits) |

## 1. Scope and acceptance criteria

A stuck step ran forever, a cancel waited for the running step to end, and a stopped worker left its run to wait until the claim ran out.

- **In scope:** a time limit for each step and operation, a cancel that reaches a running step, and a worker that hands its run over when it stops. Also F-09 and F-11 of SDK-8.2a and the test gaps recorded there.
- **Out of scope:** a cap on repeated attempts and holding a step for an operator (SDK-8.2c), several jobs per worker (SDK-8.2d), and a limit for a whole run.

| Id | Criterion |
|---|---|
| B1 | A step at its time limit is told to stop, and the run fails with a message that names the limit. It is not repeated |
| B2 | A step that finishes its work after that signal, and returns, is completed |
| B3 | A step that ignores the signal is left behind after a grace time, and nothing it still does is saved |
| B4 | The author sets the limit in code. An operator can replace it for one integration. The worker's maximum caps both |
| B5 | A saved limit that cannot be used, or that belongs to another integration, changes nothing |
| B6 | A cancel reaches the running step, and the step and its run become `cancelled` |
| B7 | A stopping worker first lets its step finish. When the step has ended, another worker can continue at once |
| B8 | A run is not handed over while its step is still running |
| B9 | A shutdown request is seen while a step runs |
| B10 | A refused login, an outage shorter than a claim, or a dedupe key saved in the meantime does not fail or repeat a finished step |

`StartRequestClaimSqlServerTests` shows each on SQL Server, for workflows and operations.

## 2. Changes

- **Definitions:** `WorkflowDefinition.StepTimeLimits` and `OperationDefinition.TimeLimit`.
- **Integration settings:** the host makes one setting for each step and operation, with a key that starts with `timeLimit:`. The page keeps them in a closed section, **Advanced settings**, which says how many are changed and opens by itself when a saved value cannot be used.
- **Worker settings:** a new section `StepExecution`. The worker does not start with unusable values.
- **Saving how a step ended:** tried again for up to 2 minutes when the database cannot be reached. The claim ends 2 minutes after its last renewal, so another worker can take the run up to 30 seconds earlier.
- **Startup:** both hosts refuse workflows, steps or operations whose names differ only in capital letters.
- **Database:** no migration.

**What operators will notice**

- A step that runs for more than 30 minutes fails, unless its module or the integration allows more. There was no limit before.
- A cancel takes effect within seconds, not at the end of the step.
- Stopping a worker can take up to two minutes.

## 3. Local runs

These are `local` runs of the development runner, which its rules do not count as evidence. SQL Server 2022 in a disposable container.

| Suite | Source | Result |
|---|---|---|
| SQL Server and HTTP, the affected classes: claims, module settings, administrator viability, integration configuration, missing handlers, typed launch input, recovery remediation, blocked runs | `aade04e3` | 940 passed |
| Unit | `aade04e3` | 6,811 passed, 4 skipped |
| UI shared code | `aade04e3` | 1,688 passed |
| UI components | `aade04e3` | 570 passed |
| Architecture | `aade04e3` | 39 passed |

`aade04e3` contains master `98f7f454`. The commit after it changes documents only. The same suites, with fewer SQL Server classes, also passed at `ef8e9997`.

**Not run by the implementer:** the other SQL Server classes, the honesty script and the browser suite.

## 4. Mutation evidence

Each mistake was made in a disposable clone and made at least one SQL Server test fail. All ran with row versioning off only. L18 to L21 and half of L13 are the exception: their tests exist with row versioning on only. L01 to L09, L11, L14 and L15 ran at `57dfc37b`, L16 at `0d5c140d`, the others at `ef8e9997`.

| Id | Mistake | Failed of run |
|---|---|---|
| L01 | The author's limit is ignored | 2 of 2 |
| L02 | A time-out counts as an interruption | 2 of 2 |
| L03 | The worker waits for a step that ignores the signal | 4 of 4 |
| L04 | A cancel is not looked for during a step | 2 of 2 |
| L05 | A cancelled step counts as interrupted | 2 of 2 |
| L06 | A stopping worker does not wait for its step | 2 of 2 |
| L07 | A stopping worker keeps its claim | 3 of 4 |
| L08 | A run is handed over while its step goes on | 2 of 2 |
| L09 | A shutdown request waits for the step | 2 of 2 |
| L10 | A refused login is a refusal of the result | 2 of 2 |
| L11 | A key saved in the meantime fails the run | 2 of 2 |
| L12 | Events with a key are not written at once, so equal keys of one step are not found | 2 of 2 |
| L13 | Only a lost connection, not a refused login, leaves the check without an answer | 3 of 8 |
| L14 | Item groups of a stopped step stay open | 4 of 4 |
| L15 | The step runs on the worker's own thread | 2 of 2 |
| L16 | The worker does not pass on the saved limits | 2 of 2 |
| L17 | A run is handed over while its step goes on, without an exception | 2 of 2 |
| L18 | The outcome of a step is given up when the retries end | 4 of 4 |
| L19 | A commit whose answer never came is forgotten | 1 of 4 |
| L20 | A step that was left behind can still save items | 2 of 2 |
| L21 | The worker's maximum is ignored | 2 of 2 |

Earlier forms of L12 and L13 escaped at `57dfc37b`. Their tests were changed and then caught them.

## 5. Independent review

A separate agent first read `a4cf4396`, without running anything. The findings are fixed in `ef8e9997`, before its own runs.

| ID | Finding | Handling |
|---|---|---|
| R-01 Medium | A login refused while the worker checks whether a result was saved fails a finished step | No error of that check counts as an answer. Tested with and without the commit arriving |
| R-02 Medium | A database restart that outlasts the retries, about 4 seconds, repeats a finished step | The outcome is tried again for up to 2 minutes |
| R-03 Low | Step names that differ only in capital letters break the settings of every module | Both hosts refuse them at startup and name the module |
| R-04 Low | Dedupe keys that only SQL Server finds equal can fail a finished step | SQL Server compares them |
| R-05 Low | A step left behind by a stopping worker can still save items | Refused once the worker has gone on |
| R-06 Low | Missing controls: the worker's maximum, a lost claim with a step that ignores the signal, and L08 without an exception | Two tests and L17 |
| R-07 Informational | A stopping worker hands over only when the interruption is a cancellation. After another error the run waits for its claim to end | Accepted. Nothing is lost |
| R-08 Medium | An existing HTTP test of the integration settings list fails, because it did not expect the new time limits in that list | The test now expects them, and that only they are advanced |

R-08 came from the reviewer's own runs at `f912ef61`. There, 26 unit and 30 SQL Server tests of its own passed, including one for each of R-01 to R-05. The Release build passed. The complete solution suite was stopped by the two-hour limit for a command on this machine, with 13,057 passed and only R-08 failed. That is no complete run: six SQL Server test classes, among them the claim tests, had no result yet. The reviewer therefore ran the suite in parts.

The reviewer also noted that the test for R-03 covered the shared function but neither host. Each host now has its own test.

**Verdict: accepted** at `fda29913`, tree `c7ebf3ef`, on 2026-12-30, with R-01 to R-06 and R-08 closed, R-07 accepted and no obligations. Only this record changed after that commit. The reviewer's results there:

| Check | Result |
|---|---|
| Integration tests, in five parts | 4,593 passed. Only the opt-in `AuditClassificationBenchmark` is not among them |
| SQL honesty script | 0 violations |
| Unit | 6,811 passed, 4 skipped |
| UI shared code, UI components | 1,688 and 570 passed |
| Architecture, AppHost diagnostics, end-to-end | 39, 7 and 1 passed |
| Browser suite | 396 passed, 5 skipped |
| The reviewer's own SQL Server tests | 30 passed |
| Mistakes L01 to L21, and seven of the reviewer's own | 28 of 28 caught, in each isolation mode that their tests have |

Only the browser suite ran as a formal verification of the exact commit. The others are local runs, and the complete solution suite has not run to its end in one piece. The hosted checks on the pull request do that.

## 6. Remaining risks

- **A step that ignores the signal keeps running** in the worker process, possibly until the worker restarts. Nothing it does is recorded, but its outside effects are real. The run's message says that it may still be working.
- **A value above the worker's maximum is accepted and then cut** to that maximum. The Management Host does not know the settings of the workers. The help text of the setting says so.
- **A saved limit belongs to the workflow's id and the step's name.** After a module renames either, the author's limit applies again and the saved value stays unused.
- **No test** covers the fallback when ending a transaction fails.
- **An outage of more than about 90 seconds** at the moment a step ends still repeats that step. The same happens when the worker is stopped during a shorter one. Holding such a step for an operator is SDK-8.2c.
- **Carried over:** a step can still repeat without end while every save of its result times out. A cap belongs to SDK-8.2c.

## 7. Pull request and closure

| | |
|---|---|
| PR | #59, head `c42e852fa6f69f01f5e30d916e1ad1f04e632184`, base `98f7f454` |
| Required checks at the PR head (run 52819085048) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `59ee224c10810c31955807a44c455ff52df39a49` (2026-12-31) |
| Post-merge CI on the merge commit (run 52872652366) | `build-and-test`: success. `browser-security`: success |
