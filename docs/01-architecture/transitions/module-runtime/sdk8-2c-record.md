# SDK-8.2c: interrupted steps

| | |
|---|---|
| Status | `merged` (PR #63, 2026-12-31) |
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
| C9 | A held run is on Control Center however old it is, in the run list, and in a platform event when the installation has turned lifecycle events on |
| C10 | The worker does not start when a rule names a step that does not exist, or gives a number that cannot apply |

`StartRequestClaimSqlServerTests` shows C1 to C8 on SQL Server.

## 2. Changes

- **Definitions:** `WorkflowDefinition.StepsSafeToRepeat` and `StepRepeatLimits`, `OperationDefinition.SafeToRepeat` and `RepeatLimit`.
- **For steps:** `StepOutcomeUnknownException`, `Attempt`, `SaveStepData` and `ReadStepDataAsync` on the step context.
- **Database:** one migration, `Sdk82c_HeldRuns`. It adds columns that may be empty and changes no data.
- **API:** `POST /api/runs/{id}/held-step`. The run's details say why it is held.
- **Platform event:** `apperture.execution.run.held`. Off by default, like the other lifecycle events: it needs `PlatformEvents:Enabled` and `PlatformEvents:ExecutionLifecycle:Enabled`.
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

**Known limits**

- A step that reports that it cannot tell is held only when the report can be saved. When the database is away or the run was lost, a step that is marked as safe runs again. The guide for module authors says so.
- A renamed step of a workflow fails its run, as before. A renamed operation keeps its interrupted attempts.

## 4. Mutation evidence

Each mistake was made in a disposable clone, H01 to H14 at `22893f09`, H15 and H16 at `f10d6242`, H17 and H18 at `1013c61d`, and made at least one SQL Server test fail. Without a mistake, the same clone passed. Row versioning was off, except for H04, H13 and half of H10 and of H15 to H18.

| Id | Mistake | Failed of run |
|---|---|---|
| H01 | A step with no rule repeats | 2 of 4 |
| H02 | One repeat too few | 6 of 6 |
| H03 | A confirmed step runs again | 2 of 2 |
| H04 | The module's number of repeats is ignored | 4 of 4 |
| H05 | A decision does not start the count again | 4 of 4 |
| H06 | A step that cannot tell fails its run | 2 of 2 |
| H07 | A cancel does not end a run that waits, as it was before | 3 of 3 |
| H08 | A decision about an older attempt counts | 2 of 2 |
| H09 | A held run keeps its claim (workflows only) | 1 of 2 |
| H10 | What a step saved is lost | 2 of 2 |
| H11 | A cancelled run leaves its queued requests | 1 of 1 |
| H12 | The reason does not say that the step was repeated | 2 of 2 |
| H13 | Anyone may decide | 2 of 2 |
| H14 | The run is not locked for a decision. The database still lets only one count, but the other person gets an unclear error | 2 of 2 |
| H15 | Attempts from before an operation was renamed do not count | 6 of 6 |
| H16 | A park does not wait for the worker that is holding the run | 3 of 4 |
| H17 | A cancel does not lock the run | 6 of 8 |
| H18 | A decision counts only for the attempts under an operation's last name | 2 of 3 |

## 5. Local runs

Each project in a container, at `2e199d1d`, which contains NAV-3.1.

| Tests | Result |
|---|---|
| Unit | 6,923 passed, 4 skipped |
| Management UI components | 743 passed |
| Management UI shared | 1,719 passed |
| Architecture | 39 passed |
| SQL Server: start requests, park and resume, operator actions, typed inputs, operation items, missing handlers | 303 passed |
| SQL Server, the held, parked and cancelled runs again at `1013c61d`, which added tests only | 65 passed |

## 6. Review

An independent reviewer read the code at `7ebbce3b` first.

| Id | Severity | Finding | Answer |
|---|---|---|---|
| F1 | Medium | After a module renamed an operation, its interrupted or confirmed step ran again | Fixed. An operation's attempts count whatever they were called |
| F2 | Low | A park could be recorded for a run that was being held at that moment, and would stay open | Fixed. A park or resume locks the start request first |
| F3 | Low | The guide promised more for `StepOutcomeUnknownException` than holds | Guide and section 3 say when it is not held |
| F4 | Low | A decision without an attempt was read as attempt 0 | Fixed. It is refused |
| F5 | Low | The platform event is off by default, and that was not said | Said in C9, section 2 and the guide |
| F6 | Low | Many held runs could hide new failures on Control Center | Fixed. Up to half of the places stay free for them |
| F7 | Low | ADR-0019 said that nothing of a step's return value is kept | ADR amended, guide extended |
| F8 | Low | An operation whose worker stopped while reading the inputs was held, although its step had not begun | Fixed |
| F9 | Low | The dialog on the run page lost the focus and, after a failed refresh, what was typed | Fixed |

Five smaller remarks were followed too: the signal catalog, the authorization document, the message after a cancel, held runs of a schedule on Control Center, and a comment in the polling sample.

The reviewer then built `70e0b6eb` themselves and ran it: all suites above, 378 SQL Server and HTTP tests, 44 cases of their own, and 10 mistakes of their own. All tests passed and each mistake was caught. They found no defect in the final code and accepted it with three obligations:

- **The hosted checks pass on the commit that is merged.** See section 8.
- **Not seen in a browser:** that the keyboard focus returns to the button after the dialog closes. The code and a component test say so.
- **Two rules had no test** (N3): a cancel locks the run, and a decision counts for every name of an operation. The tests were added in `1013c61d`, with H17 and H18.

## 7. Remaining risks

- **A schedule goes on while a run is held.** Each later run can be held too, and there is no list to decide about several at once.
- **A step that is marked as safe but is not** does its work twice. Apperture cannot check what a module says.
- **An operator who confirms a step by mistake** lets the run go on without that work. The reason is required and audited.
- The known limits in section 3.

## 8. Pull request and closure

| | |
|---|---|
| PR | #63, head `e893d83e553e077a9f5b620578d6f10838120164`, base `e4158111` |
| Required checks at the PR head (run 53040432803) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `00fcc9c796ab5d3062950c40b727b20cd02c157f` (2026-12-31) |
