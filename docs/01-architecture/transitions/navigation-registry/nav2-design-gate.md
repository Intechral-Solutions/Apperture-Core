# NAV-2: Navigation registry, item links and shell. Design gate

Date: 2026-12-29
Status: **NAV-2.0 design gate. Approved by the product owner on 2026-12-29.** Section 14 records the answers. NAV-2.1 was approved to build at the same time; every later package needs its own start.
Baseline HEAD: `cd1218c9`.
Governing contract: [rc1-program-gate.md](../../rc1-program-gate.md), decisions D-14, D-15 and D-17, and sections 6.2, 6.6 and 6.11.

Labels:

- **Code fact**: read in the repository at the baseline HEAD. Nothing was executed.
- **Ruling**: NAV-2.0 decision, binding on implementation packages once approved.
- **Contract**: what a package must build and prove.
- **Recommendation**: needs an owner answer before it binds.

Paths: `UI` is `src/Apperture.ControlPlane/Apperture.Management.Ui.Client/`, `US` is `src/Apperture.ControlPlane/Apperture.Management.Ui.Shared/`, `SEC` is `src/Apperture.ControlPlane/Apperture.ControlPlane.Security/`, `API` is `src/Apperture.ControlPlane/Apperture.Management.Api/Controllers/`, `APP` is `src/Apperture.Core/Apperture.Core.Application/`.

## 1. Baseline (code facts)

| # | Fact | Evidence |
|---|---|---|
| 1 | 105 `@page` routes. Trails come from 97 ordered matchers | `US/ManagementBreadcrumbResolver.cs` |
| 2 | Section ownership is a separate if-chain. `/connections` and `/schedules` resolve to Config, `/runs` to Control Center | `US/RouteToSectionResolver.cs` |
| 3 | Menus are static. Connections and Schedules are in no menu. `DomainMenuItem.Icon` is never set | `US/ControlPanelMenuDefinitions.cs` |
| 4 | Rail icons are fixed in the rail. Clicking Integrations or Business Data opens the panel without navigating | `UI/Organisms/NavRail.razor` |
| 5 | The panel is open and locked together, so there is no preview state. It is unmounted while closed (UIX-2) | `UI/Layout/MainLayout.razor` |
| 6 | An unknown capability token allows the item, and a test pins that. If the menu call fails, the client shows an unfiltered copy | `API/MenusController.cs`, `MenusControllerCapabilityTests`, `UI/Services/DomainMenuService.cs` |
| 7 | The server writes page addresses in inventory, control activity, control center and dashboard results, resource-context resources, and the notification pipeline test | `SEC/InventoryQueryService.cs`, `SEC/ControlActivityQueryService.cs`, `SEC/ControlCenterQueryService.cs`, `SEC/Dashboard/*`, `SEC/NotificationPipelineTestService.cs` |
| 8 | Some of those are filtered lists, not items: failed runs since a time, audit for a run | `SEC/Dashboard/ExecutionsDashboardCardProvider.cs`, `SEC/InventoryQueryService.cs` |
| 9 | One typed origin exists (demo customer to run) | `ManagementNavigationContextCatalog` |
| 10 | Notification templates hold a typed `actionUrl`, rendered into `RenderedActionUrl`. One built-in uses it | `APP/Notifications/ExpectedRunMissingNotificationDefinitionSeed.cs` |
| 11 | `ValidateActionUrl` returns early for any text containing `{{`, and accepts any text starting with `/`, including `//host` | `APP/Notifications/NotificationTemplateValidator.cs` |
| 12 | Notification emails use `ShellUi:ManagementHostUrl`. Account emails use `ShellUi:ManagementUiUrl` | `SEC/NotificationLiveRenderContextResolver.cs`, `SEC/AccountSecurityLinkBuilder.cs` |
| 13 | Client reads of run, connection, schedule, integration, user and role throw on 404, so their "not found" branches are not reached | `GetFromJsonAsync` in the management client |
| 14 | Schedule list and detail need the manage-schedules permission | `API/SchedulesController.cs` |

## 2. Navigation registry

**Ruling.** One `NavigationRegistry` in `US` describes every page. Menus, section ownership, static titles and rail defaults derive from it.

| Field | Meaning |
|---|---|
| `Key` | Stable page key, for example `runs.list`, `runs.detail` |
| `RoutePattern` | The `@page` template. One entry per template; an alias names its canonical key |
| `Title`, `MenuLabel` | Page and crumb title ("Runs"); menu text when different ("All Runs") |
| `Icon` | Icon key (section 4). Required |
| `Domain` | Owning area: decides the active rail icon and menu |
| `MenuParent`, `MenuOrder` | Place in the menu. Null for a page that has no menu entry |
| `BreadcrumbParent` | Structural parent page. Independent of `MenuParent` |
| `Capability` | Existing token, or an explicit `SignedInOnly`. Required on every menu entry, never blank. A page without a menu entry states none, because its page and API decide |
| `ItemType` | Set on an item's own page and its sections |
| `IsDomainDefault` | One ordered candidate list per domain. The first permitted page wins |

**Contract.**

- The three parents (`Domain`, `MenuParent`, `BreadcrumbParent`) are separate fields and are never inferred from each other.
- A test reflects over every `@page` route and fails if one has no entry. The reverse also holds.
- A test fails on a duplicate key, a missing parent, a parent cycle, a domain without a default, or a missing icon.
- An unknown capability token denies. The pinned permissive test is rewritten.
- The menu stays filtered on the server. If the call fails, the client keeps the last menu it received in this session. With none, the panel shows Retry and a link to Control Center. It never shows the unfiltered copy. The rail is still seeded with area names, without entries, for a stable first paint.
- NAV-2.1 migrates menus, ownership and titles. Existing trail matchers stay, except those whose root changes in NAV-2.3. NAV-3.1 moves the remaining structure to `BreadcrumbParent`.
- NAV-2.1 changes these details on purpose. Four pages get a static title of their own: `/access-request`, `/config/platform-settings` and `/config/developer` had none, and `/config/governance/roles/new` said "Role". An address that has no page takes the area of the page above it, or none; until now `/control`, `/runtimes`, `/operations`, `/workflows`, `/attention` and `/dashboard` lit an area for any address below them. A test pins each.
- An item id that equals a literal sibling address, such as `new` or `requests`, resolves to nothing, because the router would open that other page.
- Module contributions keep today's rule: only into known domains. NAV-2 adds no module icon or item type.

## 3. Item links

**Ruling.** Two typed values replace server-written addresses. The client alone turns them into routes.

| Value | Fields | Use |
|---|---|---|
| `ItemLink` | `Type`, `Id`, optional `View` | One item or one of its sections. INP-1 adds an anchor with the first link to a field |
| `PageLink` | `PageKey`, optional filters from a fixed list per page | A list or landing page, such as failed runs since a time |

**Contract.**

- The records live in `Apperture.Core.Domain`, which both the server and the browser client already reference. They contain no route text.
- **Types** reuse the names in `AuditTargetTypes` where one exists. First set: `integration`, `connection`, `schedule`, `run`, `application`, `user`, `role`. `run` covers both workflow and operation runs. `application` maps to `resource_context`. NAV-2.7 adds the types that today's server results need: `module`, `notification_definition`, `shutdown_request`, and `runtime_instance` for the page that lists one runtime's shutdown requests. A shutdown request is only known within its runtime, so its link id is both ids joined with `~`, the runtime first. INP-1 adds settings, requests and run items.
- **Ids** use the existing safe-key rule: at most 128 characters, and none of `/ \ ? # :` or `..`.
- **Views** are declared per type. An unknown view opens the item's main page.
- **Compact form** is `type~id`, or `type~id~view`, with each part escaped. NAV-3.1 uses it for the trail. The query stays free of names and addresses.
- **Resolver.** `NavigationLinks.TryResolve` in `US` returns a route or nothing. Nothing renders as plain text, never as a dead link.
- **One component.** `ItemLinkAnchor` renders an item link and is the only place a trail is attached later. It evolves from `DrillInLink`.
- **Links grant nothing.** The server omits a link only where it already omits the item. The page still checks permission.
- **A guard test** fails on new server code that builds a page address. Links in emails are the only allowed exceptions: the permanent notification link (section 8) and the existing account links in `SEC/AccountSecurityLinkBuilder.cs`.
- `BuildCreateConnectionHref(connectorId, returnUrl)` has no callers and carries an address in a link. NAV-2.7 deletes it.

## 4. Icons

**Ruling.** A platform enum `NavIcon` maps to Heroicons in the client. No other code names a Heroicon for navigation.

- **Areas:** ControlCenter, Integrations, Services, BusinessData, Config.
- **Items:** Integration, Connection, Schedule, Run, Application, User, Role, Module, Component, Notification, Contact, Team, Audit, Panel.
- **Pages:** Overview, Inventory, Execute, Permissions, Settings, Security, Diagnostics, Developer, Collection, Customer, Account.
- **Reserved:** Service, Schema, Table, Entity, Operation, Workspace.

ACT-1 owns action icons and adds them to the same enum. Icons beside text are `aria-hidden`. An icon alone always has an accessible name.

## 5. Areas and menus

| Area | Menu | Default |
|---|---|---|
| Control Center | Control Center, Execute, Audit | `/control/center` |
| Integrations | All Integrations, All Runs, All Schedules | First permitted, in that order |
| Services | All Connections | `/connections` |
| Business Data | Collections, Customers | `/business-data` |
| Config | As today | `/config` |

**Contract.** Order follows ADR-0044. No route changes. An area with no permitted entry is absent. Services has no page, route family, entity or permission (D-14). All Runs keeps today's access behaviour; All Schedules needs manage-schedules, All Connections needs view-connections.

Structural trails become `Integrations / Runs / {run}`, `Integrations / Schedules / {schedule}`, `Services / Connections / {connection}` and `Integrations / {integration} / {tab}`. The NAV-3.0 rules are unchanged; its examples that start at "Control Center / Runs" predate this move. `StripAutomationRunsRoot` is updated with the roots.

## 6. Rail behaviour

**Ruling.** The panel stays in the page flow. There is no overlay. Hover never opens or closes it, so UIX-2's mount rule holds (section 14, B).

| Input | Panel closed | Panel open |
|---|---|---|
| Click, Enter or Space | Go to the area's default and open the panel | Go to the area's default |
| Hover | Name tooltip | After 200 ms, show that area's menu as a preview |
| Keyboard focus | Name tooltip | As hover |
| Pointer and focus leave rail and panel | Nothing | After 300 ms, restore the menu of the current page |
| Escape | Nothing | Restore the menu of the current page and focus its rail icon |
| First tap on another area | Go to its default and open the panel | Preview its menu |
| Second tap on it | n/a | Go to its default |

- The preview is a separate `PreviewDomain` value. `currentDomainName` always follows the page. `aria-current` stays on the page's area.
- The preview changes the panel's content only. It must not call layout `StateHasChanged` during navigation.
- The rail is a `<nav>` with a name. A group row without a page becomes a real button with `aria-expanded`.
- Both delays are constants in one place and may be tuned from use.

## 7. Menu tree

**Ruling.** A new `NavTree` component. `SqlStructureBrowser` is not changed.

- Roles `tree`, `treeitem` and `group`, with `aria-level` and `aria-expanded` on the item. One tab stop, with roving `tabindex`.
- Right opens a closed branch, then moves to its first child. Left closes an open branch, then moves to its parent. Up, Down, Home and End move through visible items. Letters search by name. Enter follows the link.
- The plus or minus is left of the item. It is a pointer target separate from the link, at least 24 by 24 CSS pixels, and hidden from screen readers because the tree item carries the state.
- Children load on first opening. States: loading, loaded, empty, failed with Retry, and truncated with "Show all".
- Existing full-width disclosure rows keep their look and behaviour.

**Integration nodes.** `GET /api/navigation/integrations?contextId=` returns id, name, state, `hasSchedules` and `hasConnections` for active integrations the caller may read. It is ordered by name and returns 25 plus a truncation flag. The two flags are false when the caller may not read that family.

| Under | Children | A child opens |
|---|---|---|
| All Integrations | Active integrations, then their hub sections | The integration page or section |
| All Runs | Active integrations | `/runs?integrationId=` (section 14, C) |
| All Schedules | Those with schedules | `/schedules?integrationId=` |
| All Connections | Those with connections | `/connections?integrationId=` |

`integrationId` is new on the schedules and connections lists. It follows LST-1's URL rules and shows a removable chip with the integration's name. Nodes refresh when the resource context changes. Items without an integration remain in the unfiltered lists.

## 8. Notification targets

**Ruling.** A template names a target source and an optional view. The event supplies the id. `actionUrl` is removed, not deprecated.

| Target source | Id comes from |
|---|---|
| Run, Integration, Schedule | The instance's stored `RunId`, `IntegrationId`, `ScheduleId` |
| None | No target |

- The notification instance gets `TargetType`, `TargetId` and `TargetView`. `RenderedActionUrl` is dropped.
- A template offers only sources its event type can supply. If the id is absent when the event fires, the instance is still sent, without a target.
- Connection is not offered yet. No notification event or instance carries a connection id today. It is added when an event does.
- The action text stays an author's field.
- **Opening.** Target page, else the admin instance detail when permitted, else the inbox. The bell passes no origin. The inbox page passes itself as origin once NAV-3.1 exists.
- **Email.** The link is `{ShellUi:ManagementUiUrl}/open/{type}/{id}[/{view}]`. The client's `/open` page resolves it and replaces the history entry. It survives sign-in through the existing local return path. An unknown type shows the "no longer available" message. `ManagementHostUrl` is no longer used for email links. Without a configured UI origin, the email has no link.
- `/open` is a reserved prefix. No page or module may claim it.

**Migration (one).** Rewrite `/integrations/{{integration.id}}/schedule-diagnostics` to source Integration, view `schedule-diagnostics`. Convert stored addresses that match a registered item route exactly. Clear the rest and report the count in the migration output. Follow the reseed precedent `20260702120000_S8B_ExpectedRunMissingTemplateActionUrl`. Prove it on SQL Server with a row of each kind.

## 9. Messages for an item that cannot be opened

**Ruling.** One `ItemUnavailable` component, used by every item page and by `/open`.

| Case | Cause | Text pattern | Way onward |
|---|---|---|---|
| Missing | 404 | "This {type} is no longer available." | Its list, if permitted |
| Not permitted | 403 | "You do not have permission to view this {type}." | Previous page, else the first permitted area |
| Changed | Item loads in a state the link did not expect | The item, with one line naming the change | Continue on the page |
| Failed | Network, timeout or 5xx | "This {type} could not be loaded." | Retry |

- Client reads return a typed result (`Found`, `Missing`, `Forbidden`, `Failed`) and stop throwing for 404. Raw exception text is never shown.
- The 403 and 404 distinction stays as each API makes it today. An API that hides existence with 404 keeps doing so.
- No name appears in the Missing or Not permitted cases.
- NAV-2 supplies the Changed layout. The feature that knows the state, such as INP-1, supplies the sentence.

## 10. Boundaries

- **ACT-1** decides where each action leads. NAV-2 gives it one primitive: return to the origin if valid, else open the item's own page.
- **NAV-3.1** owns the trail in the address, the arrow, trimming, real names in parent crumbs and the removal of Back buttons.
- **INP-1** adds item types and views for forms, settings and requests, and first uses targets for waiting runs (INP-1.7).

Not included: URL changes, migration of every trail matcher, module icons or item types, a separate view-schedules permission, saved menu state across sessions.

## 11. Packages

NAV-2.7 and NAV-2.8 are new; the audit plan had no package for messages or targets.

| Package | Scope | Depends on |
|---|---|---|
| NAV-2.1 | Sections 2 and 3 (records, resolver, component). Menu unchanged | 2.0 |
| NAV-2.2 | Section 4 | 2.1 |
| NAV-2.3 | Section 5 | 2.1 |
| NAV-2.4 | Section 6 | 2.2, 2.3 |
| NAV-2.5 | Section 7, component | 2.2 |
| NAV-2.6 | Section 7, integration nodes and list filters | 2.3, 2.4, 2.5 |
| NAV-2.7 | Section 9, and replacement of every address in fact 7 | 2.1 |
| NAV-2.8 | Section 8 | 2.1, 2.7 |

**Ruling (section 14, A).** NAV-3.1 starts after 2.1, 2.3 and 2.7. ACT-1 starts after 2.2. NAV-2.8 lands before INP-1.7. Section 5 of the program gate records this order.

If NAV-2.8 is likely to be delayed, fact 11 is fixed first as a small separate change.

## 12. Tests

| Package | Proof |
|---|---|
| 2.1 | Registry consistency. Menu snapshot per capability set, equal before and after. Unknown token denies. Item link round trip, bad ids, unknown type and view |
| 2.2 | Every menu entry and tree node class has an icon. No icon-only control without a name |
| 2.3 | New areas per capability set, including areas that disappear. Trails and active area for every moved route |
| 2.4 | Browser: each cell of the section 6 table, by mouse, keyboard and touch |
| 2.5 | bUnit: every key, async states, link and expander kept apart |
| 2.6 | Endpoint permission and context filtering, cap, flags. List filters and chip |
| 2.7 | Each item page against 404, 403 and 5xx. Guard test for server addresses |
| 2.8 | Migration on SQL Server. Open from bell, inbox and email, signed in and signed out. Outside addresses cannot be stored |

**Pinned tests to rewrite, citing D-14 and D-15:** `Nav1OperatorInformationArchitectureTests`, `Epic100ShellDomainNavigationTests`, `ShellSectionOwnerTests`, `Epic101ManagementBreadcrumbResolverTests`, `Uix2ManagementBreadcrumbStabilizationTests`, `Uix4ContextualBreadcrumbsTests`, `ComponentsNavigationTests`, `MenusControllerCapabilityTests`. **To check and adjust if affected:** `Epic99*`, `S3ProductShell*`, `Uix3AffectedRecordNavigationTests`, `Uix4LinkIntegrityTests`, `Epic33CrossNavigationTests`, `CatalogNavigationRenderTests`.

## 13. Risks

| Risk | Control |
|---|---|
| Registry work changes the menu by accident | Snapshot per capability set before NAV-2.3 |
| Preview re-renders the layout during navigation | Preview state is separate; UIX-2 tests stay |
| A stored notification loses its link | Migration reports the count; the notification still opens its details |
| `/open` reveals that an item exists | It only resolves the route. The item API decides 403 or 404 |
| NAV-3.1 beside 2.4 to 2.6 causes conflicts | NAV-3.1 works in the trail and link component; the others work in the rail and panel |

## 14. Product-owner answers

Answered on 2026-12-29 ("yes to all").

| # | Question | Answer |
|---|---|---|
| A | May NAV-3.1 start after NAV-2.1, 2.3 and 2.7, instead of after all of NAV-2? | Yes |
| B | Does hovering change the menu only while the panel is open? (Audit Q-07) | Yes |
| C | Do integrations under All Runs, All Schedules and All Connections open the filtered full list? (Audit Q-08) | Yes |

Building any package needs its own start instruction.
