# SDK-8.2c: interrupted steps

| | |
|---|---|
| Status | `in review`, not merged |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.7, amended on 2026-12-31 |
| How it works | [Start request claims](../../current-architecture-tracking.md#start-request-claims-current-baseline). For module authors: [Interrupted steps](../../../05-modules/module-authoring-guide.md#interrupted-steps) and [Data for later steps](../../../05-modules/module-authoring-guide.md#data-for-later-steps) |

## 1. Scope and acceptance criteria

When a worker stops, crashes or loses the database in the middle of a step, nobody can know whether the step's work was done. The step simply ran again, without limit.

- **In scope:** the rule that decides what happens to an interrupted step, runs that are held for an operator, the operator's decision, data that a step saves for later steps, and F-10 of SDK-8.2a.
- **Out of scope:** several jobs per worker (SDK-8.2d), runs that wait for an operator's answer and step kinds (SDK-8.2e), repeating a step that failed, a list for deciding several held runs together, and stopping a schedule while an earlier run is held.

| Id | Criterion |
|---|---|
| C1 | An interrupted step runs again only when its module says that it is safe to repeat. Otherwise its run is held |
| C2 | A safe step runs again three times, or as often as its module says (1 to 10), counted since an operator last decided. Then its run is held |
| C3 | A step can report that it cannot tell whether its work was done. Its run is held at once |
| C4 | No worker takes a held run. An operator lets the step run again, confirms that it is done, or cancels the run. This works while no worker is running |
| C5 | A confirmed step never runs again, and the run goes on after it |
| C6 | A decision needs permission to control the run, is audited with its reason, and counts only for the attempt the operator saw. Of two at the same time, one counts |
| C7 | A cancel ends a held or parked run at once. A cancel that was asked for first wins over a hold |
| C8 | A later step on another worker reads what an earlier step saved. Nothing is kept from an attempt that did not complete |
| C9 | A held run is on Control Center however old it is, in the run list, and in a platform event |
| C10 | The worker does not start when a rule names a step that does not exist, or gives a number that cannot apply |

`StartRequestClaimSqlServerTests` shows C1 to C8 on SQL Server.

## 2. Changes

- **Definitions:** `WorkflowDefinition.StepsSafeToRepeat` and `StepRepeatLimits`, `OperationDefinition.SafeToRepeat` and `RepeatLimit`.
- **For steps:** `StepOutcomeUnknownException`, `Attempt`, `SaveStepData` and `ReadStepDataAsync` on the step context.
- **Database:** one migration, `Sdk82c_HeldRuns`. It adds columns that may be empty and changes no data.
- **API:** `POST /api/runs/{id}/held-step`. The run's details say why it is held.
- **Platform event:** `apperture.execution.run.held`.
- **Fixed on the way:** a cancel of a parked run was recorded but never applied, because no worker takes a parked run. H07 below shows it.

**Rules of the shipped modules**

| Module | Safe to repeat | Held |
|---|---|---|
| Hello World | Every step and the operation | |
| File import | Validate | Parse, ProcessRows, Complete |
| API polling | Validate, Poll | Compare, ProcessChanges, Complete |
| UNISA payment plans | DownloadFiles, Complete | ProcessSignedLoanFiles, ProcessTransFiles |
| Student review (proof) | Validate, Complete | SyncRecentStudents |

The two samples keep their batch in the worker's memory. After a worker was lost, "run again" of a later step fails with a message that the batch is gone.

**What operators will notice**

- An update of the workers can hold runs. A stopping worker gives its step 60 seconds. A longer step without a rule is then interrupted, and its run waits for a decision.
- A held run does not stop its schedule. Later runs still start.

## 3. Upgrade

Stop the workers, start the Management Host, then start the workers. An earlier worker repeats every interrupted step and does not know a confirmed one. A run that was interrupted before the upgrade follows the new rules. Going back is described in the migration.

