# SDK-8.1: a step without a handler fails

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 9 |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 audit](../../../audits/rc1-architecture-audit-and-program-plan.md) finding X-05 and package SDK-8.1; [RC1 gate](../../rc1-program-gate.md) section 2, requirement 7 |

## 1. Scope and acceptance criteria

- **In scope:** what happens when a workflow step or an operation has no registered handler, at worker startup and at run time.
- **Out of scope / not changed:** time limits, claim renewal, recovery, saved step progress, required CI, SQL honesty rules and allow-lists, public SDK contracts, licensing. Runs whose handlers exist behave as before.
- **Acceptance criteria:**
  1. A run that reaches a step or operation without a handler is recorded as failed, and no later step runs. Shown by `MissingStepHandlerTests` and `MissingStepHandlerSqlServerTests`.
  2. A handler that ran and returned `null` still completes. Shown by `MissingStepHandlerTests`.
  3. A worker with an incomplete module does not start, no other hosted service starts, and the error names every missing step. Shown by `WorkerHostStepHandlerStartupTests`.
  4. Every module the worker ships with is complete. Shown by the same class.

## 2. Identity of what was validated

| | |
|---|---|
| Base commit | `98037f1edeb9ed0bcc5662345bdf6fe5111ad79c` |
| Branch | `feat/sdk-8.1-handler-correctness`, full clone |
| Reviewed HEAD | `027abe12abce92000fe30205022165b127b7b9ed` |
| Tree | `152b17b03a6b71e6f4435ce9407e80a3f8d4f96c` |
| Working tree when validated | clean for the integration runs and both review rounds. The unit run after remediation used the same content before it was committed |
| Commits since base | `9196f6f7` change, `d00c98f7` SQL test setup, `027abe12` review remediation. This record follows as a documentation-only commit |

## 3. Changes

- **Run time:** `DefaultWorkflowExecutor` throws the new `StepHandlerNotFoundException` instead of returning no result, which was recorded as completed. Both start-request processors map it to the code `step_handler_missing`.
- **Startup:** `WorkerHostStartupValidation` checks every step and operation of every registered module, enabled or not. `WorkerHostStepHandlerRegistration` runs that check before any hosted service starts. The registry used to be built inside the polling loop, where an error is logged and tried again instead of stopping the worker.
- **Where the code appears:** only in the optional run-failed platform event. Lifecycle events are off by default. The run record holds the message, which names the step and the module, and not the code.
- **Tests and documents:** three new test classes, one test-map rule, one paragraph in the module authoring guide.
- **Contracts and protections touched:** none.
- **Effect on existing installations:** a worker that carries an incomplete module refuses to start after this change. All five modules in this repository are complete.

## 4. Validation

**Environment.** Development runner in Linux containers, .NET 10 SDK image of the runner, SQL Server 2022 (16.0.4250.1) in a disposable container. Port 14333 not used.

**There is no complete verification run.** The one started at `d00c98f7` was stopped after two hours by a limit on background commands, during the integration tests. The classes it had not finished were then run separately. The runner labels such runs local iteration, not evidence.

| Run | Commit | Executed | Passed | Failed |
|---|---|---|---|---|
| `sdk81-verify2`, stopped, no verdict: unit, architecture, UI, diagnostics and most integration tests | `d00c98f7` | no total | 12,534 reported before the stop | 0 |
| `sdk81-rest1` attempt 1, the 44 unfinished classes | `d00c98f7` | 707 | 706 | 1 |
| `sdk81-rest1` attempt 2, the failed class after one that creates the shared database | `d00c98f7` | 4 | 4 | 0 |
| `sdk81-base1`, the failed class alone | `98037f1e` | 1 | 0 | 1 |
| `sdk81-fix1` attempt 2, unit test project | content of `027abe12` | 6,408 | 6,408 | 0 (4 skipped) |

- **The one failure is not caused by this change.** `WorkflowExternalControlSqlServerTests` needs a shared database that another class creates. It fails the same way alone at the base commit, and passes when that class runs first.
- **Coverage:** all 12,841 distinct tests that passed in the last complete run (20 December, base code) also passed here, plus the new ones.
- **SQL execution honesty:** pass at `d00c98f7`: 4,365 executed, 227 allow-listed, 0 violations. No SQL test code changed after it.
- **Isolation modes:** 1,543 cases passed with row versioning on and 1,543 with it off.
- **Not run:** the browser suite (66 tests are opt-in and did not execute) and any hosted check. Nothing had been pushed.

## 5. Mutation and regression-catch evidence

| ID | Protected property | Mutation | Outcome |
|---|---|---|---|
| M1 | A missing handler fails the run | return no result again | caught |
| M2 | Workflow failure code | remove the mapping | caught |
| M3 | Operation failure code | remove the mapping | caught |
| M4 | The startup check is registered | remove it | caught |
| M5 | The check runs first | run it in normal start order | caught |
| M6 | Workflow steps are checked | skip them | caught |
| M7 | Operations are checked | skip them | caught |
| F2 | The worker uses the checked registration | inline registry in `Program.cs` | caught |
| F3a | Operations are looked up as the executor does | look up by manifest id | caught |
| F3b | A workflow cannot name another module | remove the check | caught |

M1 to M7 ran at `9196f6f7`, F2 to F3b at `027abe12`. The baseline was green before each set, and the source was restored and clean after it.

## 6. Evidence and checksums

Archived with the steward's private project records, in `evidence/2026-12-28-sdk8.1`: result files, logs, mutation scripts, both review reports and a checksum file. SHA-256 of `SHA256SUMS`: `a63dcfc83c2fda2e607c50f1aeb5cb12097f20e29f5fd1a06b4a0fe8d5883f18`. The archive is on another local drive, not off the machine.

## 7. Independent review

| Round | Reviewer | Commit | Verdict | Findings |
|---|---|---|---|---|
| 1 | Separate agent, own clone and builds | `d00c98f7` | Accept with bounded obligations | F1 Medium, F2 to F4 Low, F5 and F6 Informational |
| 2 | Same reviewer, closure | `027abe12` | Accept with bounded obligations | F1 to F4 closed; F7 Low, new |

| ID | Finding | Handling |
|---|---|---|
| F1 | The guide said the run carries the failure code. It does not | Fixed in `027abe12`, closed by reviewer. This record says the same |
| F2 | Nothing tested that the worker uses the checked registration | Fixed in `027abe12`, closed by reviewer |
| F3 | The lookup by the definition's module id was untested | Fixed in `027abe12`, closed by reviewer |
| F4 | The test map missed five classes | Fixed in `027abe12`, closed by reviewer |
| F5 | A workflow that declares no steps completes having done nothing | Existing behaviour. Carried to SDK-8.3 |
| F6 | The list of shipped modules in the test is a copy of the worker's list | No action. The startup check covers a module missing from the test |
| F7 | The F2 guard does not see the unused helper `AddAppertureStepExecution`, which would replace the checked registry with an empty one | Open, Low. Nothing calls the helper. Carried to SDK-8.6, which reworks module composition |

**Open obligation (O3).** One complete green run of the final commit before merge: the runner's `verify --suite solution`, or the hosted `build-and-test`. The hosted `browser-security` check is required as well.

## 8. Remaining risks and owner decisions

- **Residual risks:** F7 (Low). A healthy worker and the refusal to start have not been exercised on Windows, because the worker does not run on Linux yet.
- **Owner decisions needed:** permission to push and open the pull request.
- **Known limits of the evidence:** no single run covers the whole solution at the final commit, so effects of test order across the whole suite are not shown.

## 9. Pull request and closure

| | |
|---|---|
| PR | #51, head `58a46637a654c7660283e5bfd5be571cceca4d74`, base `98037f1e` |
| Required checks at the PR head (run 52265695216) | `build-and-test`: success. `browser-security`: success |
| Obligation O3 | Met by that run: the whole solution passed in one hosted run at the PR head |
| Merge commit on `master` | `9a659d7f2824bd3bc58443498a908ca570c2fef2` (2026-12-28) |
| Post-merge CI on the merge commit (run 52276297435) | `build-and-test`: success. `browser-security`: success |
| Branch tip is an ancestor of `origin/master` | yes |
| Clone and branch retired | no, waits for the owner |
