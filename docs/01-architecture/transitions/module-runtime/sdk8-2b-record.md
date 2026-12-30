# SDK-8.2b: time limits, cancel and clean shutdown

| | |
|---|---|
| Status | `in progress`: full runs and the independent review are still to do |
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
| B10 | A refused login, or a dedupe key saved in the meantime, does not fail or repeat a finished step |

`StartRequestClaimSqlServerTests` shows each on SQL Server, for workflows and operations.

## 2. Changes

- **Definitions:** `WorkflowDefinition.StepTimeLimits` and `OperationDefinition.TimeLimit`.
- **Integration settings:** the host makes one setting for each step and operation, with a key that starts with `timeLimit:`. The page keeps them in a closed section, **Advanced settings**, which says how many are changed and opens by itself when a saved value cannot be used.
- **Worker settings:** a new section `StepExecution`. The worker does not start with unusable values.
- **Database:** no migration.

**What operators will notice**

- A step that runs for more than 30 minutes fails, unless its module or the integration allows more. There was no limit before.
- A cancel takes effect within seconds, not at the end of the step.
- Stopping a worker can take up to two minutes.

## 3. Local runs

These are `local` runs of the development runner, which its rules do not count as evidence. SQL Server 2022 in a disposable container.

| Suite | Source | Result |
|---|---|---|
| `StartRequestClaimSqlServerTests` and `ModuleSettingsSqlServerTests` | `0d5c140d` | 191 passed |
| Unit: runtime, integration, settings and worker host | `0d5c140d` | 644 passed |
| UI components: settings | `0d5c140d` | 10 passed |
| UI shared code: settings | `0d5c140d` | 51 passed |

**Not run yet:** the full suites, the other SQL Server classes, and the browser suite.

## 4. Mutation evidence

Each mistake was made in a disposable clone and made at least one SQL Server test fail. All ran with row versioning off only. L01 to L11, L14 and L15 ran at `57dfc37b`; L12, L13 and L16 at `0d5c140d`.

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
| L12 | Trailing spaces make another key | 2 of 2 |
| L13 | A connection lost during the check is not tried again | 1 of 2 |
| L14 | Item groups of a stopped step stay open | 4 of 4 |
| L15 | The step runs on the worker's own thread | 2 of 2 |
| L16 | The worker does not pass on the saved limits | 2 of 2 |

L12 and L13 escaped at `57dfc37b`. Their tests were changed and then caught them.

## 5. Independent review

To do.

## 6. Remaining risks

- **A step that ignores the signal keeps running** in the worker process, possibly until the worker restarts. Nothing it does is recorded, but its outside effects are real. The run's message says that it may still be working.
- **A value above the worker's maximum is accepted and then cut** to that maximum. The Management Host does not know the settings of the workers. The help text of the setting says so.
- **A saved limit belongs to the workflow's id and the step's name.** After a module renames either, the author's limit applies again and the saved value stays unused.
- **No test** covers the fallback when ending a transaction fails.
- **Carried over:** a step can still repeat without end while every save of its result times out. A cap belongs to SDK-8.2c.

## 7. Pull request and closure

To do.
