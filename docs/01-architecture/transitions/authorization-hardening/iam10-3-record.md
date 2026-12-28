# IAM-10.3: consistent authorization decision, step-up and denial records

| | |
|---|---|
| Status | implementing: code complete, validation incomplete (§4) |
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

| Run | Result |
|---|---|
| Unit, governance and audit filter (local iteration) | 2,545 passed, 0 failed, 0 skipped |
| SQL and host, both isolation modes | not yet run to completion; one attempt was interrupted when the workstation ran out of memory and counts as not passed |
| `verify --suite solution` at the exact commit | pending |

## 5. Mutation evidence

Pending: 16 mutations, one or more for each property in §1, in a disposable clone.

## 6. Evidence and checksums

Pending.

## 7. Independent review

Pending.

## 8. Remaining risks and owner decisions

- Services not moved to the enforcer refuse correctly but leave no denial row. They move when they are next changed (P-31: no mass migration).
- The denial row has no throttle, as the gate rules. A caller who repeats a refused request writes a row each time.
- `connection.read` is Standard. If it were reclassified, the inventory and component listings, which try the connection list and hide what is refused, would start to write rows.
- The action name `governance.authorization.denied` is new vocabulary and is permanent once stored.

## 9. Pull request and closure

None. Pushing and opening a pull request need the owner's instruction.
