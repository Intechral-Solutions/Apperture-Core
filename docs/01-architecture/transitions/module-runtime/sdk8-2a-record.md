# SDK-8.2a: safe claims and short transactions

| | |
|---|---|
| Status | `in review`, not merged |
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

These are `local` runs of the development runner, which its rules do not count as evidence. SQL Server 2022 (16.0.4250.1) in a disposable container. Port 14333 was not used. All are of `f2799d46`, except the related classes, which ran on `47d4bdf0`; the only commit between them adds a test.

| Suite | Result |
|---|---|
| `StartRequestClaimSqlServerTests` | 62 passed: 31 with row versioning off, 31 with it on |
| Unit | 6,711 passed, 4 skipped (none of the skips is new) |
| Architecture | passed, on `47d4bdf0` |
| Management UI shared code | 1,497 passed |
| 11 related SQL Server class groups | 373 passed, 6 failed |
| The classes of those 6, with classes that create the shared test database | 32 passed, on `f2799d46` |

**The 6 failures are not caused by this change.** Those tests need a shared database that another class creates, and it had not run. They fail in the same way at the base commit.

**Not run:** the browser suite, the Management UI component tests, the SQL execution honesty script and the whole solution in one run. The hosted checks cover the solution, the script and the browser security tests.

## 5. Mutation evidence

Each of these mistakes was made at `f2799d46` in a disposable clone and made at least one SQL Server test fail, for the reason expected. The unedited code passed the same tests first, and the source was restored after each.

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

The mistakes ran with row versioning off only.

**Old code.** A probe on the code before this change showed a finished step running again after a stop, a read of the run timing out during a step with row versioning off, and, after a lost connection, two workers in the same step at once with only one attempt recorded. The new tests cannot be compiled against that code.

## 6. Independent review

Not done yet.

## 7. Remaining risks

- **A step can run twice.** An interrupted step is repeated, so an effect in another system can happen again. This was already so, for the whole run. Holding such a step for an operator is SDK-8.2c.
- **A step that ignores its cancellation token** keeps running after its claim is lost, possibly beside its replacement. Nothing it does is recorded, but its outside effects are real.
- **File import and API polling keep data in worker memory between steps.** After a worker is lost, their next step fails with a clear message instead of continuing.
- **A module that opens its own service scope** and writes platform events or items there bypasses the claim check. No module in this repository does.
- **Workers were run in containers on Linux only.** The worker host itself still targets Windows and was not started there.

## 8. Pull request and closure

None yet.
