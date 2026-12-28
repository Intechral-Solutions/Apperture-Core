# IAM-10.3: consistent authorization decision, step-up and denial records

| | |
|---|---|
| Status | in review: local validation done except the complete solution suite (§4) |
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
| Reviewed HEAD and tree | pending |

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

21 mutations, each one edit in a disposable clone on a tree whose unit tests were green, with the file restored from the commit; the unit tests caught all 21.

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
| M14, M15 | A platform permission is flagged; a service asks the role evaluator directly |

## 6. Evidence and checksums

Runner records with checksums on the workstation, under the run ids above (`~/.local/state/apperture-runner/runs`). They are local iterations, which the runner never marks as evidence.

## 7. Independent review

Pending.

## 8. Remaining risks and owner decisions

- Services not moved to the enforcer refuse correctly but leave no denial row. They move when they are next changed (P-31: no mass migration).
- The denial row has no throttle, as the gate rules. A caller who repeats a refused request writes a row each time.
- `connection.read` is Standard. If it were reclassified, the inventory and component listings, which try the connection list and hide what is refused, would start to write rows.
- The action name `governance.authorization.denied` is new vocabulary and is permanent once stored.

## 9. Pull request and closure

None. Pushing and opening a pull request need the owner's instruction.
