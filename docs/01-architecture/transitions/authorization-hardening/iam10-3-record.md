# IAM-10.3: consistent authorization decision, step-up and denial records

| | |
|---|---|
| Status | `merged`; the complete suite ran in the hosted checks of the pull request (§9), not locally (§4) |
| Scope source | [Design gate](iam10-design-gate.md): P-28, P-29, P-30(a), P-31; acceptance A10.3.1 to A10.3.4 |

## 1. Scope and acceptance criteria

- **In scope:** the typed decision, step-up at the authorization seam, the shared enforcer and its denial row, its adoption by the services IAM-10.2 and this package touch, the verification of two capability flags, deletion of the unreferenced result scaffold.
- **Not changed:** no permission is flagged for step-up, no grant or role changes, no schema change, no new way to be allowed. The generic 403 body is unchanged. Required CI, SQL honesty rules and the review procedure are untouched. Services not listed in §3 keep the Boolean call.

| # | Criterion | Shown by |
|---|---|---|
| A10.3.1 | Each reason for its cause; Boolean equals `Allowed` over the call-site corpus | `AuthorizationDecisionTests` (U) |
| A10.3.2 | No step-up exemption on any allow path; a guard for a non-current actor | `StepUpEnforcementTests` (U), `AuthorizationSeamGuardTests` (G), `RoleAuthorityHostHttpTests.A_flagged_permission_is_refused_…` (H, both modes) |
| A10.3.3 | Exactly one row for an enforced Elevated or Critical denial; none for Standard, questions and capability queries | `AuthorizationEnforcerTests`, `RoleAuthorityEnforcementTests`, `ConnectionLifecycleAuditTests` (U), `RoleAuthoritySqlServerTests.Denials` (S, both modes), `RoleAuthorityHostHttpTests` (H, both modes) |
| A10.3.4 | `CanSearchDirectory` and `CanVerifyConnections` match their routes | `AuthorizationRemovalHostHttpTests` (H): both directory searches, test-connect |

## 2. Identity of what was validated

| | |
|---|---|
| Base commit | `98037f1edeb9ed0bcc5662345bdf6fe5111ad79c` |
| Merged from `master` | `9a659d7f` (SDK-8.1), before the review; no file in common, no conflict. The runs of §4 were made before this merge |
| Branch | `feat/iam-10.3-authorization-decision` (full clone, not pushed) |
| Reviewed HEAD and tree | `7e6bc7fb199a524bdca18759dd986cc8b2e9421f`, tree `5c67bd2246c56983feff08c9fd918c54ec065389`; later commits hold only the points in §7 |

## 3. Changes

- **Decision.** `AuthorizationDecision` with an outcome, a reason, the permission and its catalog sensitivity. `DecideAsync` sits beside each Boolean method. An unset outcome is a denial.
- **Seam.** `DelegatingAuthorizationService` asks the role evaluator, then enforces the declared flag. The definition is found by action and resource type, never by scope, and the strictest match wins, so a flag cannot be escaped by asking at another scope. A legacy marker session never satisfies it; neither does a check for anyone but the current principal, which is also logged as an error.
- **Enforcer.** `IAuthorizationEnforcer.RequireAsync` replaces the private helpers of `UserManagementService`, `UserProvisioningService`, `OperationalTeamManagementService` and `ConnectionManagementService`. Within an audited unit, `FindDenialAsync` or `Deny` hands the refusal to the unit, which writes the row after its rollback, so a decision refused under the locks is recorded once.
- **Audit.** One new W3 action, `governance.authorization.denied`: permission identity, sensitivity (absent when the catalog does not define the permission) and reason.
- **HTTP.** The host's exception handler maps a missing step-up to the existing `auth.strong_authentication.*` codes (403, or 409 when not configured), which only some routes did themselves before.
- **Behaviour that differs from before with no flag set:** the denial rows, and nothing else that a caller can see.

**Facts established on the way.** `workflow.execute` on `WorkflowInstance` is checked by six services but only modules define it. With no module that declares it, it has no sensitivity and cannot carry a flag; the check then logs a warning. A guard pins it as the only such permission.

## 4. Validation

Linux container runner (`scripts/dev/container/runner.sh`), disposable SQL Server; port 14333 is never used. Local iterations are not evidence.

| Run (runner id, attempt) | Result |
|---|---|
| All unit tests (`iam103-unitall`, 1) | 6,469: 6,465 passed, 0 failed, 4 skipped (three need Windows DPAPI, one is an opt-in timing diagnostic) |
| Architecture tests (`iam103-arch`, 1) | 38 passed |
| SQL and host, role authority, viability, ownership moves, removals, Entra governance (`iam103-sql`, 4) | 1,627: 1,566 passed, 61 failed. Every failure was `ConnectionLifecycleSqlServerTests`, whose harness did not pass the new audit writer; no other class failed |
| SQL and host, every connection and ownership class, after the harness fix (`iam103-sql`, 5) | 655 passed, 0 failed |
| SQL and host, the other classes near the change, and the SQL honesty check (`iam103-rest`, 1) | 424 passed, 0 failed; honesty check passed |
| Unit, governance and audit filter, after six more tests (`iam103-dev`, 10) | 2,551 passed, 0 failed |
| `verify --suite solution` | not run: it needs about 2 h 45 min on this workstation |

An earlier SQL attempt (`iam103-sql`, 3) was interrupted when the workstation ran out of memory and counts as not passed. The class filters cover the SQL classes near the change, not the whole integration project.

## 5. Mutation evidence

24 mutations, each one edit in a disposable clone on a tree whose unit tests were green, with the file restored from the commit; the unit tests caught all 24.

| ID | Mutation |
|---|---|
| M01 to M04 | The seam ignores the flag; a marker session satisfies it; another actor satisfies it; "not configured" is reported as "required" |
| M05 | Every denial has the same reason |
| M06 to M08 | A Standard denial is recorded; no denial is recorded; the in-unit check writes a row of its own |
| M09, M17 to M21 | A denial decided under the locks is thrown without its row: assignment, permission replacement, creation, creation with grants, removal, initial role |
| M10 | The locked re-check of a connection is dropped |
| M11 | The definition lookup compares scopes |
| M12, M16 | A missing step-up becomes the generic refusal; the host drops its code |
| M13 | The directory-search capability asks for another permission |
| M22 to M24 | A refused batch asks again for each person; each of the two listings lets a missing step-up escape |
| M14, M15 | A platform permission is flagged; a service asks the role evaluator directly |

## 6. Evidence and checksums

Runner records with checksums on the workstation, under the run ids above (`~/.local/state/apperture-runner/runs`). They are local iterations, which the runner never marks as evidence.

## 7. Independent review

| Round | Reviewer | Exact commit | Verdict | Findings |
|---|---|---|---|---|
| 1 | A separate reviewing agent, on its own clone and build | `95e696b1a49971176e9606d3132edaa83b911562` | Accept with bounded obligations | F1 Low (Medium if one row per refused request is a hard requirement), F2 and F3 Low, F4 to F9 informational; no route to wider access or past step-up found |

The reviewer's own runs at that commit: 6,487 unit tests passed and 4 skipped; 3,548 of 3,549 SQL and host tests passed, both isolation modes; the honesty check passed. The one failure, `RecoveryWorkflowRemediationSqlServerTests`, needs a database another class creates; it fails the same way alone at the base commit. The reviewer added 11 mutations of their own; two escaped (F3).

| ID | Finding | Disposition |
|---|---|---|
| F1 | A batch refused for its initial role left one row per person | Fixed: the refusal ends the batch, every person is reported, one row. `A_caller_who_may_not_assign_the_role_is_refused_once_for_the_whole_batch_…` fails on the old behaviour |
| F2 | The API contract said reads write no row; the Elevated team list does | Contract corrected; the page loads are listed in §8 |
| F3 | Nothing protected the two listings that hide what needs step-up | A case each in `InventoryQueryServiceTests` and `ComponentUsageTests` |
| F4 | The transitions index contradicted itself | Corrected |
| F5 to F8 | F5 to F7 are stated in §8, F8 above; no change | |
| F9 | The held-set guard matched one variable name | The guard now matches any `.Allows(` |

**Closure verification** (same reviewer, `7e6bc7fb199a524bdca18759dd986cc8b2e9421f`): accept with bounded obligations; F1, F2, F3, F4 and F9 closed. Their runs: 6,490 unit tests passed and 4 skipped, 38 architecture, 1,530 SQL and host, and their own database probe of the batch (one stored row, both modes). Three small points remained, fixed in the next commit and **not re-checked by the reviewer**: N1, the contract sentence on batches was too broad; N2, a case for a batch refused at a later person; N3, a wrong word in §8.

## 8. Remaining risks and owner decisions

- Services not moved to the enforcer refuse correctly but leave no denial row. They move when they are next changed (P-31: no mass migration).
- `operational_team.manage` is Elevated and also guards the team list, which five interface pages load. A user who opens one without the permission leaves a row each time. Owner's choice whether the list should get a Standard read permission later.
- A module that flags `workflow.execute` makes every check of that action need step-up, other modules' included, because a flag cannot depend on the scope asked. Relevant once a module declares step-up.
- A denial of a machine actor, or of a session whose user row no longer exists, cannot be attributed: it is logged, not stored. Nothing in production creates either.
- Counting a role's assignments for the response to a create or an update happens after the commit (existing behaviour); a caller who loses authority in between is refused, and now recorded, for a change that was made.
- The denial row has no throttle, as the gate rules. A caller who repeats a refused request writes a row each time.
- `connection.read` is Standard. If it were reclassified, the inventory and component listings, which try the connection list and hide what is refused, would start to write rows.
- The action name `governance.authorization.denied` is new vocabulary and is permanent once stored.

## 9. Pull request and closure

| | |
|---|---|
| Pull request | #52, head `b18d5ea1ad1adad0459a6eb033f26f778a9482ab` |
| Hosted checks at that head | run 52317171719: `build-and-test` and `browser-security` both succeeded |
| Merge commit | `2cfdd0783d7da3962788af5ed4a7f5e0f5b90a9e`, 2026-12-28 |
