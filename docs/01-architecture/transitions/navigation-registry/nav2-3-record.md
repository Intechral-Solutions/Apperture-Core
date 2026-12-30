# NAV-2.3: the new menu areas

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 6 |
| Owner / implementer | Product owner / Claude |
| Scope source | [NAV-2.0 design gate](nav2-design-gate.md), sections 5 and 12; program gate decisions D-14 and D-15 |

## 1. What changed

- Integrations holds All Integrations, All Runs and All Schedules. Runs is no longer under Control Center, and All Schedules is a new entry.
- Services is a new area with All Connections. It appears only for people who may view connections, unless a module adds an entry to it.
- The breadcrumbs and the highlighted area of runs, schedules, blocked work and connections follow the new places. No address changed.
- **Addition to the design gate:** the first link of a trail leads to the first page of that area in the person's own menu. Someone who may open Runs but not Integrations is sent to Runs, not to a page that refuses them. An area without any entry is plain text. Other links in a trail are not checked this way.

## 2. Properties and controls

| Property | Control |
|---|---|
| Each combination of capabilities gives the areas and entries of section 5 | `NavigationBaselineTests`, `Nav1OperatorInformationArchitectureTests` |
| Each capability opens only its own entries | `MenusControllerCapabilityTests` |
| Every parent of a moved page has the right name and address | `BreadcrumbAreaLinksTests`, `ShellSectionOwnerTests` |
| The area link follows the person's menu, also after moving to another page | `TopBarAreaLinkRenderTests` |

## 3. Local runs

All are local iteration, except the browser suite, which is a runner verification.

| Commit | Run | Result |
|---|---|---|
| `f9d1f07a` | Ui.Shared, Ui.Client, Arch, Unit | 1,688, 561, 39 and 6,719 (4 skipped) passed |
| `2487a98f`, with `f0182f39` merged in | Ui.Shared, Ui.Client, Arch, Unit | 1,688, 566, 39 and 6,786 (4 skipped) passed |
| `2487a98f` | Browser suite (`verify`) | 396 passed, 5 skipped |

Not run locally: integration tests, end-to-end tests and the whole solution in one run.

## 4. Independent review

- **Round 1** (`3a50598f`, reading only): provisional acceptance with five Low findings and one note. Three were missing tests, one was outdated text, and one asked for a browser check of the second redraw when the menus arrive.
- **Round 2** (`f9d1f07a`, with its own builds): accepted. The five findings are closed and there are no new ones. All seven deliberate mistakes were caught. In a comparison of 105 addresses, only the nine that were meant to move differ. The browser check was clean for a person without permissions and for an administrator, with ten direct loads each.
- **Left open:** someone who may not view connections and opens an old connection link sees "No menu found for 'Services'". A later navigation package handles it.
- **After the verdict, not checked by the reviewer:** the merge with `master` (`69406850`), which changed no file that this package changes, this record and its line in the transitions index.

## 5. Evidence

Archived with the steward's private project records, in `evidence/2026-12-30-nav2.3`: review requests, both reports, mutation patches, the reviewer's controls and result files, and a checksum file. SHA-256 of `SHA256SUMS`: `7e386ef0c4f8d878ce94b68d792f99518e5161d62365e2356062be8384c7df72`. The archive is on another local drive, not off the machine.

## 6. Pull request and closure

| | |
|---|---|
| PR | #58, head `5c2e4f4d2fdfbf30b1ed638e31ad9beee4f07aee`, base `f0182f39` |
| Required checks at the PR head (run 52723294132) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `98f7f454527d30ce5a0a48164236038028474958` (2026-12-30) |
| Post-merge CI on the merge commit (run 52736986585) | `build-and-test`: success. `browser-security`: success |
