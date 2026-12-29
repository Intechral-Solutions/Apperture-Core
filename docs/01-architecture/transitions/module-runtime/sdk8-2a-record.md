# SDK-8.2a: safe claims and short transactions

| | |
|---|---|
| Status | `merged`: checks are recorded in section 8 |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 2, requirement 7, and section 6.7 |
| How it works | [Start request claims](../../current-architecture-tracking.md#start-request-claims-current-baseline). For module authors: [Interrupted steps](../../../05-modules/module-authoring-guide.md#interrupted-steps) |

## 1. Scope and acceptance criteria

A run was one long transaction, from claim to end. Its lock blocked readers when row versioning is off, a lost connection rolled back every finished step, and only that lock kept a second worker away from a step longer than its claim.

- **In scope:** claims, the heartbeat, saving each change on its own, and recovery at the interrupted step, for workflows and operations.
- **Out of scope:** time limits, cancelling a running step, several jobs per worker, holding an interrupted step for an operator. Those are SDK-8.2b to 8.2d. No public SDK interface changes.

Each criterion is shown on SQL Server by `StartRequestClaimSqlServerTests`, for workflows and operations, with row versioning off and on.

| Id | Criterion |
|---|---|
| A1 | A worker displaced during a step saves nothing more: no result, event, item or final status |
| A2 | A step three times longer than its claim runs once while two workers poll |
| A3 | A reader gets an answer during a step, and it says "running" |
| A4 | A worker that stops in the last step is replaced. Finished steps are not repeated, and the interrupted step has two recorded attempts |
| A5 | Losing the database during a step repeats nothing in the same claim and records no false success |
| A6 | A failed step leaves no success event. A completed step's events are saved with it |
| A7 | No transaction is open while a step runs |
| A8 | Park, resume, cancel and SDK-8.1's missing-handler rule behave as before |
| A9 | Waiting, running, parked and finished requests survive the upgrade |
| A10 | A second claim by the same worker is a new claim |

## 2. Identity

Base `cd1218c9`, branch `feat/sdk-8.2a-safe-claims`, full clone. The reviewed commit is in section 6.

## 3. Changes

- **Migration `20261229120000_Sdk82a_StartRequestClaims`:** adds `ClaimGeneration` and `ClaimExpiresAt` to both start request tables. No existing value changes.
- **Engine, `Claims/`:** the claim, its heartbeat, and the one method that saves anything for a run. Both processors use it.
- **Worker:** each step runs in a service scope of its own. Settings that could lose a run stop the worker from starting.
- **Settings:** `LeaseTimeout` is replaced by `LeaseDuration` and `RenewInterval`. An old `LeaseTimeout` value is ignored.
- **Run history:** a new step status `interrupted`, and the events `workflow.recovered` and `operation.recovered`.

**What operators will notice**

- A run shows its steps while it runs. They used to appear at the end.
- After a worker is lost, its run continues within about 2 minutes. It used to take 10, and it started again from the first step.
- A step whose result the database refuses fails the run with "finished, but its result could not be saved. Check what it did before running it again."

**Upgrade.** Stop every worker, start the Management Host, which applies the migration, then start the workers. A worker of an earlier release does not raise the generation, so the two must not run together. A request that was running when the workers stopped starts from its first step, as it would have before.

## 4. Local runs

These are `local` runs of the development runner, which its rules do not count as evidence. SQL Server 2022 (16.0.4250.1) in a disposable container. Port 14333 was not used.

| Suite | Source | Result |
|---|---|---|
| `StartRequestClaimSqlServerTests` | `02824fe3` | 124 passed, half with row versioning off and half with it on |
| Unit | `02824fe3` | 6,716 passed, 4 skipped (none of the skips is new) |
| Architecture | `02824fe3` | 39 passed |
| Management UI shared code | `f2799d46` with two uncommitted documents | 1,497 passed |
| 11 related SQL Server class groups | `47d4bdf0` | 373 passed, 6 failed |
| The classes of those 6, with classes that create the shared test database | `f2799d46` with two uncommitted documents | 32 passed |

The reviewer's own runs at `abee1218` are in section 6.

**The 6 failures are not caused by this change.** Those tests need a shared database that another class creates, and it had not run. They fail in the same way at the base commit.

**Not run:** the browser suite, and the whole solution in one run. The hosted checks cover the solution and the browser security tests.

## 5. Mutation evidence

Each of these mistakes was made in a disposable clone and made at least one SQL Server test fail, for the reason expected. The unedited code passed the same tests first, and the source was restored after each.

| Id | Mistake | Failed of run |
|---|---|---|
| M01 | A save does not check the claim | 6 of 6 |
| M02 | An item does not check the claim | 2 of 4 |
| M03 | No heartbeat | 4 of 4 |
| M04 | Displacement is not signalled | 2 of 2 |
| M05 | Recovery starts at the first step | 2 of 3 |
| M06 | Step events are saved at once | 6 of 6 |
| M07 | A failed step keeps all events | 2 of 2 |
| M08 | A transaction is open during the step | 2 of 2 |
| M09 | A lost commit answer is not checked for a run | 2 of 2 |
| M10 | A lost commit answer is not checked for an item | 2 of 2 |
| M11 | A refused result is left for another try | 2 of 2 |
| M12 | An interrupted step counts as failed | 2 of 4 |
| M13 | A claim does not raise the generation | 6 of 6 |
| M14 | A running request without expiry is not claimable | 2 of 2 |
| M15 | The poll skips runs whose claim ran out | 2 of 2 |
| M16 | A cancel during the last step is ignored | 1 of 2 |
| M17 | A claim is free before it runs out | 2 of 2 |
| M18 | Open item groups stay open | 2 of 2 |
| F01 | A failure declared after the stop signal fails the run | 2 of 2 |
| F02 | A normal return after the stop signal is an interruption | 2 of 2 |
| F03 | A failed commit counts as a refusal | 8 of 8 |
| F04 | A lost connection counts as a refusal | 4 of 8 |
| F05 | Any existing row counts as saved | 2 of 2 |
| F06 | A refused failure is not saved without its events | 2 of 2 |
| F07 | A known dedupe key is not looked up | 2 of 2 |
| F08 | An item retry takes the first item | 2 of 3 |
| F09 | An interrupted item never counts | 1 of 3 |
| F10 | A rollback keeps the interrupted attempt | 2 of 2 |
| F11 | A workflow ignores a cancel in its last step | 1 of 2 |
| F12 | Only the error number shows that a connection was lost | 2 of 8 |
| F13 | A save goes ahead after its transaction is gone | 2 of 2 |

M01 to M18 ran at `f2799d46`, F01 to F13 at `02824fe3`. All ran with row versioning off only.

**Old code.** A probe on the code before this change showed a finished step running again after a stop, a read of the run timing out during a step with row versioning off, and, after a lost connection, two workers in the same step at once with only one attempt recorded. The new tests cannot be compiled against that code.

## 6. Independent review

| Round | Reviewer | Commit | Verdict |
|---|---|---|---|
| 1 | Separate agent, own clones and builds | `abee1218` | Reject: F-01 and F-02 block |
| 2 | The same reviewer | `82ca2516` | Accept, with one obligation: state two more limits in section 7. F-01 to F-08 are closed |

This record is the only file changed after `82ca2516`.

In round 1 the reviewer ran 62 claim tests, 691 other integration tests, 496 audit tests, 6,711 unit, 39 architecture, 1,497 shared UI and 543 UI component tests. All passed. The SQL execution honesty script passed with 4,446 executed and 0 violations.

| ID | Finding | Handling |
|---|---|---|
| F-01 High | A step that stops early when told to, and returns normally, is recorded as completed | Owner's decision, 2026-12-29: a normal return is trusted, so finished work is not repeated. The guide now says to throw when stopping early. A failure declared after the signal is now an interruption |
| F-02 Medium | A saved outcome was overwritten as failed when the commit's answer was lost to a time-out. A dropped connection failed a finished run | Any error from a commit is followed by a check of what was saved. Time-outs and broken connections are tried again and never count as a refusal |
| F-03 Medium | A failure that could not be saved repeated the step | Saved again without the step's events. Dropped connections as in F-02 |
| F-04 Medium | An item retry took the outcome of the interrupted attempt | The attempt that finished decides. If it saved no item, the interrupted attempt's item counts |
| F-05 Medium | After a rollback, an earlier worker could not continue an interrupted run | `Down` removes the recorded attempts of the step each unfinished run is at |
| F-06 Low | An event with a known dedupe key failed the run | Left out, as before |
| F-07 Low | Two mistakes escaped the tests | A test for each |
| F-08 Low | This record misstated which source some runs tested | Corrected in section 4 |

**Found by the implementer after round 1.** When a connection broke between two statements of a save, the next statement got a new connection without the transaction. The run could then fail although nothing was refused, and an item could be saved after another worker had taken the run. Both are fixed, and nothing is saved once its transaction is gone (F12 and F13).

In round 2 the reviewer ran 124 claim tests, 691 other integration tests, 65 audit tests, 6,716 unit, 39 architecture, 1,497 shared UI and 543 UI component tests. All passed. The honesty script passed with 4,508 executed and 0 violations. The reviewer repeated F01 to F13 and all were caught.

Round 2 found three more points, all Low. None is fixed in this change:

| ID | Finding | Handling |
|---|---|---|
| F-09 Low | If the database refuses the login when a step finishes, the save is not tried again, and the step runs again after its claim ends | Open, for SDK-8.2b |
| F-10 Low | A save that always times out repeats the step without end | Stated in section 7. A cap or a hold belongs to SDK-8.2c |
| F-11 Low | An event's dedupe key can still fail a finished run, if another writer saves the same key at the same moment or two keys differ only by a trailing space | Open, for SDK-8.2b. No step in this repository sets a dedupe key |

Three of the reviewer's five extra mutations escaped the tests: the fallback when ending a transaction fails, the rollback of a parked run (the reviewer's own probe shows that it works), and a connection lost while checking what was saved. Tests for them are open, for SDK-8.2b.

## 7. Remaining risks

- **A handler that stops halfway and returns without an error** is recorded as completed. The owner accepted this on 2026-12-29. No module in this repository does it.
- **A step can run twice.** An interrupted step is repeated, so an effect in another system can happen again. This was already so, for the whole run. Holding such a step for an operator is SDK-8.2c.
- **A step can repeat without end.** If the database answers but every save of the step's result times out, for example because a table stays locked, the run stays `running` and each new claim runs the step again. Nothing limits this until SDK-8.2c.
- **An item retry compares the clocks of two workers.** If the interrupted worker's clock is about 1.5 to 2 minutes ahead or more, its item can be taken for the one that finished. Keep worker clocks synchronized.
- **A step that ignores its cancellation token** keeps running after its claim is lost, possibly beside its replacement. Nothing it does is recorded, but its outside effects are real.
- **File import and API polling keep data in worker memory between steps.** After a worker is lost, their next step fails with a clear message instead of continuing.
- **A module that opens its own service scope** and writes platform events or items there bypasses the claim check. No module in this repository does.
- **A failed item of an interrupted attempt** can be retried by an operator while the run is being recovered, as any failed item can.
- **Workers were run in containers on Linux only.** The worker host itself still targets Windows and was not started there.

## 8. Pull request and closure

| | |
|---|---|
| PR | #55, head `94569b5c085e9d6e2958bf3f11b390b79730686c`, base `cd1218c9` |
| Required checks at the PR head (run 52543023620, attempt 2) | `build-and-test`: success. `browser-security`: success. In attempt 1 `build-and-test` failed |
| Merge commit on `master` | `ed335a031cab264f4a66b1e393a4fad23a4d001b` (2026-12-29) |
| Post-merge CI on the merge commit (run 52605075443) | `build-and-test`: success. `browser-security`: success |
