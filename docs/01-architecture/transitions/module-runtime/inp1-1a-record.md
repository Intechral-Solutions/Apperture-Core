# INP-1.1a: typed launch inputs

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 8 |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.10 and the approved [operator input conventions](../../../05-modules/operator-input-conventions.md), added here because the gate asks for them with this package |
| How to use it | [Launch inputs in the module authoring guide](../../../05-modules/module-authoring-guide.md#launch-inputs-operations-and-procedures) |

## 1. Scope and acceptance criteria

- **In scope:** one description of a procedure's or operation's launch inputs, used by the form, the launch check, retries and the running step; conversion of the modules in this repository.
- **Out of scope:** settings and connection declarations, values for schedules, new form controls, lookups, conditions and wizards. No database change.

| Id | Criterion | Shown by |
|---|---|---|
| A1 | A name typed at launch appears in Hello World's result | `TypedLaunchInputSqlServerTests`, both isolation modes; fails on the old code (section 5) |
| A2 | Every type reaches the step with the same value | `TypedLaunchInputProcessorTests`, workflow and operation |
| A3 | A bad description stops startup and names module, procedure and input | `InputSpecificationFaultTests`, `ModuleInputStartupTests` |
| A4 | Bad values are refused before a run exists | `LaunchRefusalTests`, `IntegrationProcedureServiceTests`, `ManagementHostGovernanceHttpTests` (counts rows) |
| A5 | One reader of descriptions and saved values | `SingleInputReaderSourceGuardTests`, with self-tests |
| A6 | Requests saved before the upgrade still run | `TypedLaunchInputProcessorTests`, `TypedLaunchInputSqlServerTests` |
| A7 | Launch, retry and run detail behave as before | Existing unit, form, HTTP and browser suites |
| A8 | No step reads an undeclared input | Inventory (section 3), `DeclaredInputContractTests`, the module test host, the source guard |
| A9 | Inputs can be read and checked with the SDK alone | `InputSpecificationJsonTests`, and an architecture test that `Shared.Kernel` references only the .NET base libraries |

## 2. Identity

Base `9a659d7f`, then `master` at `afcf4b74` merged in as `ca55334c`; the only conflict was a row in the transitions index. Branch `feat/inp-1.1a-typed-launch-inputs`, full clone. Accepted by the review: `ffbe81ac948f97571b39345a6d0315c19ff41aea`, tree `652df4645f1a7610346f6469e7450906951441a9`. Later commits change only this record and one sentence of the authoring guide, and were not reviewed again.

## 3. Changes

- **Model:** `Apperture.Shared.Kernel.Inputs`. `Inputs` replaces the `ParameterSchema` text on `ProcedureDefinition`, `OperationDefinition` and `ModuleProcedureDeclaration`. This breaks the source of any module outside this repository.
- **Removed:** both readers of the schema text and the modules' private conversion helpers.
- **Module test host:** checks and types values as a launch does, and fails a step that looks up an undeclared name.

Inputs that steps read but no form offered before:

| Module | Undeclared before | Now |
|---|---|---|
| Hello World, Greet | `emitDemoPlatformEvent`, `successMode`, `failureMode`, `simulateFailure` | Optional inputs |
| Hello World, Operation ping | `name`, `successMode` | Optional inputs |
| File import | `failOnFirstError`, `maxRowsPerImport` | Optional inputs |
| API polling | `includeDeleted`, `pageSize`, `maxRecordsPerSync` | Optional inputs |
| File import and API polling retries | retry values | Set by Apperture, refused at launch |
| Student review proof | run id and correlation id | Read from the step context |

**What operators will notice**

- The sample forms show the inputs above. Yes-or-no inputs are checkboxes, and fixture and snapshot ids are lists.
- An unknown name is refused. It used to be ignored.
- `$top` outside 1 to 100 is refused at launch. It used to be adjusted.
- A direct start that names a procedure which does not start that target is refused. It used to run.
- A retry whose saved values no longer fit is refused and names the inputs.
- Greet's result names the person: "HelloWorld workflow completed for Ada."

## 4. Local runs

These are `local` runs of the development runner, which its rules do not count as evidence. They are of `ac15241f`, which holds the fixes from the first review; the browser run is of `a4f7c56f`, also after them.

| Suite | Result |
|---|---|
| Unit | 6,698 passed, 4 skipped (none of the skips is new) |
| Architecture | 39 passed |
| Management UI components | 543 passed |
| Management UI shared code | 1,497 passed, counted by the reviewer on `ffbe81ac` (the implementer's filter ran 1,458 of them) |
| SQL: typed inputs, governance HTTP, operator action audit, schedule dispatch, missing handler, recovery, operation items, API polling, module seams, request trust | 194 passed |
| Browser, whole suite | 396 passed, 5 skipped (this package does not change that project) |

Before the merge `RecoveryWorkflowRemediationSqlServerTests` failed when run without the full suite, on the base commit too: it relied on another test class having created the shared database. It now creates its own.

## 5. Regression and mutation evidence

**Old code.** `TypedLaunchInputSqlServerTests` was run on `9a659d7f`, without the calls to the new check. All 6 cases failed. An operation started with the name "Ada" returned "HelloWorld operation completed." instead of "Hello, Ada!". The workflow case also depends on Hello World's new result text, so the operation case is the clean proof.

**Mutations.** Each of these 12 mistakes was made on `31c512ee` and made at least one of 230 tests fail:

worker ignores the description (workflow, operation) · launch accepts unknown names · ignores limits · ignores missing values · accepts values that Apperture sets · decimals may be rounded · run retry skips the check · item retry skips the check · procedure launch skips the check · faulty descriptions do not stop startup · a step reads an input by name.

## 6. Independent review

| Round | Reviewer | Commit | Verdict |
|---|---|---|---|
| 1 | Separate agent, own clone and builds | `2bc9068e` | Reject: F-01 and F-02 block |
| 2 | Same reviewer, closure | `ffbe81ac` | Accept with bounded obligations: F-01 to F-07 closed, nothing new |

| ID | Finding | Handling |
|---|---|---|
| F-01 Medium | A direct start that names no procedure, or a wrong one, skipped every check, including the names only Apperture may set | A name that does not start the target is refused, for workflows and operations. Without a procedure, the names Apperture sets are refused. Other values of a workflow start without a procedure still pass unchecked: that is the agreed design, and the raw start screen uses it |
| F-02 Medium | A procedure that declares nothing over an operation that does was launched and shown without inputs, while the worker used the operation's | The procedure screen and launch use the same lookup as the worker |
| F-03 Medium | A limit wider than the property was accepted | Fault at startup |
| F-04 Low | The form rounded long decimals before sending them | Sent as typed, on both start screens. Only the procedure form has a component test |
| F-05 Low | A property without a getter, with a failing getter, or marked but not public was not named | Three named faults |
| F-06 Low | Nothing noticed when the worker left out the procedure registry | The argument is now required, so leaving it out does not compile |
| F-07 Low | Nothing noticed a refusal message that repeats the value | Test for every type |
| F-08 Informational | A procedure launch whose values are not an object gets its 400 before the permission check; the audit row of a direct start counts defaults too | No action |

**Obligations, met by the hosted run in section 8.** One complete green run of the final commit, and one green browser run of the fixed code, because both launch screens changed after the run the reviewer saw. The browser suite has since passed on `a4f7c56f`, in a local run. The hosted `build-and-test` and `browser-security` checks give both for the final commit.

The reviewer accepted the first two risks below as recorded limits.

Reports, repros and logs are archived with the steward's private project records, in `evidence/2026-12-28-inp1.1a`. SHA-256 of `SHA256SUMS`: `9089cb88a07375e73d8d5dc52fa671909e1e7a5057b5c42a349d643d2e3c5717`.

## 7. Remaining risks

- A workflow can still be started directly without naming a procedure, and then only the names Apperture sets are refused. The address is deprecated.
- A retry whose saved procedure no longer exists, or starts something else, is repeated unchecked, as before.
- Runs started by a schedule still receive no values, so a scheduled Greet has no name. That is INP-1.2.
- A saved File import or API polling request that holds `0` for a maximum now fails with a clear message. It used to fall back to the default.
- Dates and times are typed as text until the form gets its own controls.

## 8. Pull request and closure

| | |
|---|---|
| PR | #54, head `7d6a8a656a2c6b340a9640cd47e58729e29bd422`, base `afcf4b74` |
| Required checks at the PR head (run 52440352145) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `cd1218c9e9ab09f34c2a828a92bd0032c2e5c10c` (2026-12-29) |
| Post-merge CI on the merge commit (run 52447585693) | `build-and-test`: success. `browser-security`: success |
