# NAV-2.8: notification targets

| | |
|---|---|
| Status | `complete`: merged as PR #65 (2026-12-31) |
| Owner / implementer | Product owner / Claude |
| Scope source | [NAV-2.0 design gate](nav2-design-gate.md), section 8 |

## 1. What changed

- **A notification stores the item it opens, not an address.** `NotificationInstances` has `TargetType`, `TargetId` and `TargetView`. `RenderedActionUrl` is gone.
- **A template names what to open.** `target` holds a source (`run`, `integration`, `schedule` or `none`) and an optional view. The event supplies the id. A source is accepted only when the event offers its id as a template variable. A template with `actionUrl` is refused, so a template can no longer lead outside the application through its button.
- **The template form** has two lists, "Opens" and "Page", in place of the address field.
- **Opening.** The bell and the inbox open the item, else the notification's own page when permitted, else the inbox. The bell starts afresh. The inbox is the way back.
- **Emails** link to `{ShellUi:ManagementUiUrl}/open/{type}/{id}[/{view}]`. The page at `/open` replaces itself with the item's page. The link keeps working after a page moves, and after signing in. Without a configured address the email has no link. `ShellUi:ManagementHostUrl` on the Management Host is no longer read.
- `/open` is reserved. The UI host serves it for ids with a dot.

### Choices made while building

- `{{instance.baseUrl}}` now holds the UI address as well, because its description always said so.
- The email address is read when the email is sent, not when the notification is made. An email still waiting during the upgrade gets the new link.
- A variant can drop the template's target with `none`.
- What a migration prints now reaches the host's log. The counts of this migration would otherwise be lost, because the host runs it.

### Not covered

- The text and the HTML body of a template can still hold any address. Only the button was in scope.

## 2. Migration

`20261231160000_Nav28_NotificationTargets`. Stop the hosts first, and take a backup: cleared addresses do not come back.

- The built-in template for a missing run is written again.
- In other templates, `/integrations/{{integration.id}}`, `/runs/{{run.id}}` and `/schedules/{{schedule.id}}`, with a page of the item where it has one, become targets. This holds with and without `{{instance.baseUrl}}` in front.
- A stored notification address becomes a target when it is exactly the address of an item's page.
- Everything else is cleared. The numbers converted and cleared are printed.
- A template that is not strict JSON is left as it is. Its address is no longer read.
- It needs SQL Server 2017 or later, and database compatibility level 130 or higher.

## 3. Properties and controls

| Property | Control |
|---|---|
| No address can be stored in a target, and `actionUrl` is refused | `NotificationTemplateValidatorTests` |
| A template can only open what its event is about, and a missing id still sends | `NotificationTemplateValidatorTests`, `NotificationTemplateTargetTests`, `NotificationInstanceCoordinatorTests` |
| The email holds the permanent address, or no link | `NotificationDispatchProcessorTests` |
| The bell, the inbox and the email link open the item | `NotificationTargetRenderTests`, `NotificationTargetBrowserTests` (signed in and signed out) |
| Only the forwarding page uses `/open`, and every item type reaches it | `NotificationTargetOptionsTests` |
| One stored address of each kind, through the real migration, with its counts | `NotificationTargetMigrationSqlServerTests` |
| Server code writes no page address. The exception for the built-in template is gone | `ServerPageAddressGuardTests` |

## 4. Local runs

All on 31 December 2026, one at a time, together with SDK-8.2c at `e893d83e`. The unit and architecture tests ran before the last small fixes, which did not change what they read. The other rows ran after the fixes they cover.

| Suite | Result |
|---|---|
| Unit | 6,955 passed, 4 skipped |
| UI shared | 1,733 passed |
| UI client | 754 passed |
| Architecture | 39 passed |
| SQL Server: notifications and every migration test | 148 passed in the full run. The migration test of this package failed there, and passed after the fix below |
| Browser: opening notifications, and breadcrumbs | 13 passed |

**What the SQL Server run found.** `JSON_MODIFY` with `NULL` can remove more than one property. When a variant holds only `actionUrl` and the next variant has one too, it also deletes the text between them, so the first variant ends up with the address of the second. The migration now writes the object again without the address. The test has a template for this case.

The rest of the integration, browser and end-to-end tests were not run locally. The repository's checks build and run them.

## 5. Independent review

A fresh reviewer read commit `11992908` before anything was compiled. They found no way for an outside address to be reached through a target. Six findings, all answered:

| # | Finding | Answer |
|---|---|---|
| 1 | Serious: one test call did not match a changed method, so its project would not compile | Fixed |
| 2 | Serious if true: SQL Server may refuse an `nvarchar(max)` path in `JSON_MODIFY` | The path is `nvarchar(4000)` |
| 3 | Medium: the test for a missing id used a notification that was never sent | The test now has a recipient, and checks the status and the email, with and without the id |
| 4 | Minor: an address could be saved, unread, as an unknown property of `target` | Unknown properties of `target` are refused |
| 5 | Minor: the rollback note left out the templates | Added |
| 6 | Minor: three older guides named a setting or a check that is not there | The guides say so |

A second look at the fixes and the SQL Server fault, up to `f411243e`, found nothing serious or medium, and four minor points:

- The sentence about addresses in section 3 was too wide. Corrected.
- A variant with an empty name could have stopped the migration. Such a variant is now left out.
- A variant name that a template holds twice is converted once. Accepted: only a template written by hand can look like this.
- The migration writes `/` as `\/`, so a template within a few characters of the size limit could pass it. Accepted.

## 6. Evidence

The run records are kept with the project's delivery evidence, outside this repository.

## 7. Pull request and closure

| | |
|---|---|
| PR | #65, head `ed3841e05230f000856a2433f078f8d3028c8986`, base `56abf089` |
| Required checks at the PR head (run 53060296990) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `de61b66fce5d8570786b49c4d1179be429c77348` (2026-12-31) |
