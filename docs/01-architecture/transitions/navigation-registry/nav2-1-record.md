# NAV-2.1: one page list for navigation

| | |
|---|---|
| Status | `merged`: checks are recorded in section 6 |
| Owner / implementer | Product owner / Claude |
| Scope source | [NAV-2.0 design gate](nav2-design-gate.md), sections 2, 3 and 12 |

## 1. What changed

- `NavigationRegistry` describes every page once: address, title, area, icon, parent, menu entry and item type. The menus, the active rail area and static titles are read from it.
- `ItemLink` and `PageLink` name an item or a page. `NavigationLinks` alone turns them into addresses, and `ItemLinkAnchor` renders them.
- A menu entry with an unknown capability is hidden. Before, it was shown.
- When the menu cannot be loaded, the panel offers Retry. Before, it fell back to the platform menu without checking what the person may use.

The menu is the same for every combination of capabilities. The visible differences are listed in section 2 of the gate.

## 2. Properties and controls

| Property | Control |
|---|---|
| Menus, areas and titles match the old code, except the listed differences | `NavigationBaselineTests`. The same file passes on `cd1218c9` |
| Every page is in the list once, and every entry has a page | `NavigationRegistryRouteCoverageTests`, `NavigationRegistryTests` |
| An unknown capability hides the entry | `MenusControllerCapabilityTests` |
| A failed load shows no unfiltered menu and can be retried; an open panel shows entries when they arrive | `MenuLoadAndItemLinkRenderTests` |
| A link leads only to the page it names | `NavigationLinksTests`, `ItemTypeVocabularyTests` |

## 3. Local runs

All are local iteration, except the browser suite, which is a runner verification.

| Commit | Run | Result |
|---|---|---|
| `b46746b2` | Ui.Shared, Ui.Client, Unit, Arch | 1,665, 556, 6,700 (4 skipped) and 39 passed |
| `b46746b2` | `ManagementHostReliabilitySmokeTests` on SQL Server | 39 passed |
| `b46746b2` | Browser suite (`verify`) | 396 passed, 5 skipped |
| `bf16bb02`, with `ed335a03` merged in | Ui.Shared, Ui.Client, Unit, Arch | 1,665, 556, 6,718 (4 skipped) and 39 passed |

Not run locally: the whole solution in one run, the other integration tests, and the browser suite after the merge with `master`. The owner accepted the two hosted checks as the complete run for this package.

## 4. Independent review

- **Round 1** (`b1a9906f`, reading only): rejected, with two Medium findings, five Low and one note. A reserved id such as `new` opened a sibling page, and an open panel could stay on "Loading…" after a successful first load. The rest were a null filter that threw, an undeclared area change and three test gaps.
- **Round 2** (`b46746b2`, with its own builds): accepted with two obligations. All earlier findings are closed, and all 11 deliberate mistakes were caught. One new Low finding: a test could hang instead of failing.
- **After the verdict, not checked by the reviewer:** `53c74f2d` puts a time limit on that test, `bf16bb02` merges `master`, and this record. The second obligation, telling the owner about the visible differences, was met before they approved the push.

## 5. Evidence

Archived with the steward's private project records, in `evidence/2026-12-29-nav2.1`: result files, both review reports, mutation patches and a checksum file. SHA-256 of `SHA256SUMS`: `58439f81f1a5c5e5c24f7a39ea33df13866fbc1b2f23b1bb5789ddabb4014db7`. The archive is on another local drive, not off the machine.

## 6. Pull request and closure

| | |
|---|---|
| PR | #56, head `eed91899233fe1f30ae6e8b8d06b26ba1f1e5a74`, base `ed335a03` |
| Required checks at the PR head (run 52606960486) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `1266bca8fc4e1cf3f417730ddb4ab703d3a4eb88` (2026-12-29) |
| Post-merge CI on the merge commit (run 52622665307) | `build-and-test`: success. `browser-security`: success |
