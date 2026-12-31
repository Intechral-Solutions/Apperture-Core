# INP-1.2: one launch path

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 8 |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.10 and the [operator input conventions](../../../05-modules/operator-input-conventions.md) |
| How to use it | [Launch inputs in the module authoring guide](../../../05-modules/module-authoring-guide.md#launch-inputs-operations-and-procedures) |

## 1. Scope and acceptance criteria

- **In scope:** one place that works out the values of a run, for a person, an API caller, a schedule and a retry; inputs that follow a setting; the source of each value; schedules with a procedure and inputs; permission to start a procedure in order to schedule it; conversion of the sample modules.
- **Out of scope:** new form controls (INP-1.3), lookups (INP-1.4), wizards (INP-1.5).

| Id | Criterion | Shown by |
|---|---|---|
| A1 | A scheduled Greet greets the name its schedule holds | `OneLaunchPathSqlServerTests`, both isolation modes |
| A2 | Entered beats setting, and setting beats default, by hand and by schedule | `LaunchInputServiceTests`, one table for both |
| A3 | Changing "Most rows per import" changes the next import, by hand and by schedule | `OneLaunchPathSqlServerTests` |
| A4 | The run page and the API show where each value came from, and a retry keeps the original values | `RunRouteFamilyParityTests`, `ManagementHostScheduleInputsHttpTests`, `ScheduleProcedureFieldsTests`, `WorkflowRetryServiceTests` |
| A5 | Values that do not fit are refused when a schedule is saved, and nothing is stored or audited | `ManagementHostScheduleInputsHttpTests` (compares rows), `ScheduleLaunchRulesTests` |
| A6 | A schedule that stops fitting starts no run, names the input and runs again once corrected | `ScheduleDispatchTests`, `OneLaunchPathSqlServerTests` |
| A7 | Two procedures on one workflow each run as themselves | `ScheduleDispatchTests` |
| A8 | Without permission to start the procedure, a schedule cannot be created, given other inputs or turned on | `ManagementHostScheduleInputsHttpTests`, `ScheduleLaunchRulesTests` |
| A9 | A form sent unchanged records no value as entered | `ProcedureParameterFormTests`, `ManagementHostScheduleInputsHttpTests` |
| A10 | A faulty link stops both hosts and is named | `InputFromSettingTests`, one row for each rule |
| A11 | One firing starts at most one run, also after another worker takes it over | Existing suites, `OneLaunchPathSqlServerTests` |
| A12 | Existing schedules are handled as section 3 says | `OneLaunchPathSqlServerTests`, with rows from before the migration. `ScheduleDispatchTests` for work that no procedure starts |

## 2. Changes

- **`ILaunchInputService`** works out every value and its source: what was given, else the saved setting, else the default. The scheduler used to start runs without values and without checking them.
- **`[FromSetting]`** links an input to a setting of the same module. Nine settings of the sample modules are linked. They said "Not used yet" before.
- **Schedules** store their procedure and what was entered. The scheduler used to look the procedure up by its workflow and take the first match. For a workflow with two procedures it therefore checked the readiness of the wrong one.
- **Permission.** Creating a schedule, changing its procedure or inputs and turning it on now also need permission to start the procedure. Before, permission to manage schedules was enough to have any procedure started. No permission became wider.
- **Audit.** `schedule.created` and `schedule.updated` name the procedure and the inputs, never their values. `scheduler.schedule.blocked_by_inputs` is new.
- **Management API.** See [the contract](../../../04-api/contracts.md#schedule-api-epic-28-epic-38). A run's detail has `inputs`, with a label and source for each value.

**What operators will notice**

- The schedule pages ask for a procedure and its inputs. The choice of a workflow or operation is gone.
- A form shows which values come from a saved setting. Changing one there is for that run or schedule only.
- Every new schedule needs a procedure.
- Someone who may manage schedules but may not start a procedure can no longer turn on a schedule for it.

## 3. Migration

`20261230120000_Inp12_OneLaunchPath` adds four columns that may be empty. It changes no row. **Stop the workers before the upgrade:** an earlier worker starts a schedule without its procedure and inputs.

| A schedule from before | What happens |
|---|---|
| One procedure starts its target, and that needs no value | It runs as that procedure |
| One procedure starts its target, and that has a required input | It starts no run and names the input. Edit the schedule once |
| Several procedures start its target | It starts no run and asks which one. Choose it once |
| No procedure starts its target, or it belongs to no integration | It starts as before, without values |

The procedure is worked out at each firing and not written to old rows, because only the modules know which procedures start a target. Runs from before show no sources. Going back drops the columns, and with them the chosen procedures and entered values.

## 4. Regression and mutation evidence

**Broken versions.** 44 versions of the code were made, each with one rule deliberately broken, and the tests for that rule were run against each. A test caught every one at `63bde57c`. They cover where a value comes from, the link to a setting, what a schedule may store and who may change it, what a firing does, and what the forms show and send.

The first round caught 40. Nothing had tested these four rules, and each has a test now:

| Rule that was broken | Test that now catches it |
|---|---|
| A secret setting is never read into a run | `A_secret_is_never_read_into_a_run` |
| A new schedule needs a procedure | `A_new_schedule_for_work_that_no_procedure_starts_is_refused` |
| The procedure of a schedule cannot be exchanged | `The_procedure_of_a_schedule_cannot_be_exchanged` |
| A corrected schedule no longer shows its old reason | `A_schedule_whose_inputs_no_longer_fit_starts_nothing_names_the_input_and_runs_again_once_corrected` |

**Old code.** The test for A1 was run on `98f7f454`, the code before this change. That code has no place for a schedule's inputs, so the name was written into the schedule's target configuration. The run completed with "HelloWorld workflow completed." and never mentioned Ada, in both isolation modes. On this branch the same test passes.

## 5. Local runs

These are checks made during the work. They are not the final evidence.

| Commit | What ran | Result |
|---|---|---|
| `94205f51` | Page tests, architecture tests, 257 database and HTTP tests of this area | Passed |
| `7c7e34dd` | 936 unit tests of this area, all 592 management page tests | Passed |
| `63bde57c` | 723 unit tests for inputs and schedules, 22 database and HTTP tests of this change | Passed |

Then SDK-8.2b (PR #59) and NAV-2.7 (PR #60) were merged into this branch. Three files conflicted: the transitions index and the two schedule pages. The complete suites ran on that code, one at a time:

| Suite | Commit | Result |
|---|---|---|
| Unit | `db269be1` | 6,901 passed, 4 skipped |
| Management UI components | `db269be1` | 722 passed |
| Architecture, host diagnostics, end to end | `db269be1` | 39, 7 and 1 passed |
| Management UI shared code | `aceb9d81` | 1,707 passed |
| SQL and HTTP, in five parts that together hold every test | `aceb9d81` | 4,615 passed |
| Browser, on a fresh clone | `ed63bab9` | 396 passed, 5 skipped. This one ran as a formal verification of the exact commit |

`aceb9d81` differs from `db269be1` in one test file: a source check in the shared suite still named the old variable of the schedule form. It failed on `db269be1` and was corrected. The commits after `aceb9d81` bring in `master`, whose files were already here, and documents.

The SQL suite does not fit in one run on this machine. One part stopped at its time limit without a result, at 60 and again at 90 minutes, and passed when it was split. These runs used lower processor and memory limits than the runner's defaults, to leave room for other work.

## 6. Independent review

A reviewer who did not write the code read it twice, each time from an exact commit.

| Commit | Outcome |
|---|---|
| `94205f51` | Ready after fixes. Nothing blocking. One important finding: saving one input of a schedule sent back all of them, and could undo another person's change. Now only the changed inputs are sent, and they are applied to the locked row |
| `5b7ce692` | Ready. Four minor remarks, each fixed or listed in section 7 |

A second reviewer then read what came after that, and how the branch was combined with SDK-8.2b and NAV-2.7.

| Commit | Outcome |
|---|---|
| `2d9ff293` | Ready after fixes. The database test project no longer compiled, because SDK-8.2b had added a constructor argument. Three smaller remarks: a refresh that failed discarded what was typed into the open schedule form, clearing damaged inputs was reported as saved but changed nothing, and the schedule page kept the form of the schedule shown before |

All four are fixed. The second and third have a test each. The fixes were not reviewed again.

What the tests do not show: the database test for A6 corrects the schedule directly in the database and uses a stand-in for readiness, and no page test checks that both launch pages send only what was entered.

## 7. Known limits

- A setting that changes while a form is open is used with its new value, if the operator left that input alone.
- A form cannot send an empty text in place of a setting or default. Clearing the field returns it to them, and the form says so. The API can send one for an input that has only a default.
- A schedule form cannot fix an input to the value its setting has right now: typing that value counts as leaving it alone, so the input keeps following the setting. A yes/no input that was fixed cannot be returned to the setting in the form. The API can do both. INP-1.3 is the place for a control.
- Two people who change the same input of a schedule at the same time are not warned. The last one saved is kept.
- When the saved inputs of a schedule are damaged and its procedure needs none, the form has nothing to send. Entering any value replaces them, and the API can clear them.
- `POST /api/schedules` does not ask for permission to view the integration. The route below an integration does. That is older than this change.
- The direct start routes for a workflow or operation accept the name of a procedure without asking for the permissions that the procedure lists itself. That is older than this change. Starting through the procedure and scheduling it do ask.
- A run that a schedule started before this change, without a value that is required, can no longer be retried. The refusal names the input.
- When a worker stops after it started a scheduled run and before it recorded that, and the inputs stop fitting before another worker takes over, the firing is recorded as blocked although its run exists. No second run starts. Blocking by readiness behaves in the same way.

## 8. Pull request and closure

| | |
|---|---|
| PR | #61, head `683f6d757b4ee487d9e1f3cde588eaa6e58b47b9`, base `47c41861` |
| Required checks at the PR head (run 52941395766) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `54c3ff5ae5dafa169e510c073dfc186756a1e96c` (2026-12-31) |
| Post-merge CI on the merge commit (run 52951637676) | `build-and-test`: success. `browser-security`: success |
