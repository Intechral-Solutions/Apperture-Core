# S8C — HTML Email & Absolute Operator Links

> **Changed by NAV-2.8 (2026-12-31).** Notifications no longer store an address. A template names a target, emails link to `{ShellUi:ManagementUiUrl}/open/{type}/{id}`, and `ShellUi:ManagementHostUrl` is not used for emails. See the [NAV-2.8 record](../01-architecture/transitions/navigation-registry/nav2-8-record.md). The parts below about `actionUrl`, `RenderedActionUrl`, link normalization and `ManagementHostUrl` describe the earlier release.

Epic S8C makes built-in notification emails usable from email clients by composing absolute action links and sending multipart plain-text + HTML messages.

## Base URL requirement

Set `ShellUi:ManagementHostUrl` to the operator-facing management host (no trailing slash required). Live notification instances store this as `instance.baseUrl` in render context.

At email send time, relative `RenderedActionUrl` values (for example `/integrations/{id}/schedule-diagnostics`) are combined with `instance.baseUrl` to produce absolute links in email bodies.

If `instance.baseUrl` is missing or invalid, email still sends with the relative action path in plain text and HTML. Configure the management host URL for working links in external email clients.

Personal inbox navigation (S8B) continues to use relative `RenderedActionUrl` values for in-app routing.

## Email output behavior

`NotificationDispatchProcessor` composes email via `NotificationEmailMessageComposer` before SMTP dispatch:

- **Plain text:** rendered body plus an action line when `RenderedActionUrl` is present
- **HTML:** simple v1 layout (title, summary, body, action button, integration context, timestamp, footer)
- **SMTP:** `NotificationSmtpMessageBuilder` sends `multipart/alternative` when HTML is available; plain-text-only when not

All production notification email uses `NotificationEmailMessageComposer` and `Notifications:Email`. The former Epic 69 orchestrator path described in [S8D](S8D-epic69-email-parity-legacy-attention-alignment.md) was removed by NTF-C (2026-09-10).

## Link normalization

`NotificationEmailActionLinkNormalizer`:

- preserves already-absolute `http`/`https` URLs
- joins relative paths to a valid base URL without double slashes
- leaves relative paths unchanged when base URL is missing or invalid

## Deferred

- Notification subscriptions and operator delivery preferences
- Daily digest/journal
- Operational team inheritance
- Normalized Priority `0.0–1.0`
- Provider-native template editor
- Provider plugin model

## Tests

- `tests/Apperture.UnitTests/Notifications/Delivery/NotificationEmailActionLinkNormalizerTests.cs`
- `tests/Apperture.UnitTests/Notifications/Delivery/NotificationEmailMessageComposerTests.cs`
- `tests/Apperture.UnitTests/Notifications/Delivery/NotificationSmtpMessageBuilderTests.cs`
- `tests/Apperture.UnitTests/Notifications/Delivery/NotificationDispatchProcessorTests.cs` (absolute link + HTML)

See also: [S8B-v1-email-readiness-notification-deep-links.md](S8B-v1-email-readiness-notification-deep-links.md)
