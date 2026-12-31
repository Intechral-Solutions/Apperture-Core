# Epic 77C — Platform Notification Pipeline Cutover Hardening

> **Historical.** NTF-C (2026-09-10) completed the cutover and removed the dual path, `UsePlatformPipeline`, cutover-status, and preflight APIs. Current production delivery is the platform pipeline only. See [NTF-C closure](../01-architecture/transitions/ntf-c-legacy-removal/closure-report.md).

Epic 77C added operator-facing cutover status and reusable preflight checks for moving expected-run-missing notifications from Epic 69 to the platform pipeline.

## Cutover status API

> The cutover is over, and this release no longer has this status call. The list is kept as a record (checked 2026-12-31).

`GET /api/notification-diagnostics/cutover-status`

Returns:

- Active delivery path (`legacy`, `dual`, `platform`, `platform_no_delivery`)
- Platform pipeline and legacy path state
- Operating mode labels (shadow, dry-run, dual-send risk, etc.)
- Expected-run-missing built-in definition exists/enabled
- Email transport readiness (`Notifications:Email` — no secrets)
- `ShellUi:ManagementUiUrl` configured
- Preflight check list with guidance
- `CriticalPreflightPassed` heuristic (core flags + email fields)

## UI surfaces

- **Config → Notifications → Delivery** — cutover status card
- **Config → Notifications → Diagnostics** — same card at top
- **Integrations → {id} → Notifications** — existing per-integration parity/sign-off (unchanged)

## Preflight helper

`NotificationPipelineCutoverPreflight` in `Apperture.Core.Application.Notifications.Cutover` centralizes checks. `PlatformNotificationCutoverGate` moved to Core.Application; ControlPlane.Security delegates to it.

## Defaults vs host baseline

Platform setting definition default for `Notifications:UsePlatformPipeline:Enabled` remains **false** until an environment binds otherwise.

**Management.Host committed `appsettings.json` (stabilization baseline)** enables Evaluation, Instances, Delivery, and `UsePlatformPipeline` so the preferred v1 path is the **platform pipeline** (Epic 69 orchestrator skipped). Local/docker example templates may still show cutover-off for safer staged enablement — treat Host config + platform settings as the effective source of truth.

## Related

- [epic77 cutover runbook](../03-operations/epic77-expected-run-missing-notification-cutover-runbook.md)
- [S8D legacy email alignment](S8D-epic69-email-parity-legacy-attention-alignment.md)
- [S9 subscriptions](S9-notification-subscriptions-operator-delivery-preferences-v1.md)
- [S10 diagnostics](S10-notification-delivery-diagnostics-operator-transparency.md)

## Tests

- `NotificationPipelineCutoverPreflightTests`
- `PlatformPipelineCutoverGuardTests` (gate behavior)
- `Epic77CCutoverStatusUiTests`
