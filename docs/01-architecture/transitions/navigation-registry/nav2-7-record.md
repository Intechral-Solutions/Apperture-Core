# NAV-2.7: messages for an item that cannot be opened

| | |
|---|---|
| Status | `merged` (PR #60, 2026-12-31) |
| Owner / implementer | Product owner / Claude |
| Scope source | [NAV-2.0 design gate](nav2-design-gate.md), section 9 and fact 7 |

## 1. What changed

- **One message.** Every page about one item uses `ItemUnavailable` when the item is missing, not permitted or could not be read. The message never names the item and never shows the server's own text. It offers the item's list, the previous page or Retry.
- **Typed reads.** The client's single-item reads return `ItemRead<T>` with `Found`, `Missing`, `Forbidden` or `Failed`. They throw only when the caller cancels. A missing sign-in counts as `Failed`; the sign-in recovery handles it.
- **A changed item.** `ItemChangedNotice` is the layout for a feature that opens an item in an unexpected state. No feature uses it yet.
- **No page addresses from the server.** Inventory, application resources, control center, control activity and dashboard results carry a `LinkTarget`, which names an item or a page. The client finds the address. These response fields changed: `href` became `link`, `navigationHref` became `navigationLink`, and `detailLink` is now an object.
- The test email's button leads to the configured base address, not to a page in it. Without a configured address there is no button. Where the API and the user interface have different addresses, the configured one decides where the button leads, as before.
- `BuildCreateConnectionHref` is deleted.

### Additions to the design gate

- Item type `runtime_instance`. The control center links to the page that lists one runtime's shutdown requests.
- The id of a `shutdown_request` link is the runtime's id and the request's id joined with `~`, because the page needs both.
- The page of a shutdown request says that the request is no longer available when the runtime's list does not hold it. Before, it showed the list with nothing highlighted.
- Only the item's own read decides that a page has nothing to show. When another part of the page cannot be read, the item stays and the page says what is missing. A run is the exception: without its actions and timeline the page would show a half-true run.
- The result of an action stays on screen when the reload after it fails, when the person presses Retry, and while the page polls.
- "Go back" never leads to a page that showed the missing or not permitted message.
- The user page keeps the user on screen below the message when only a reload fails, so a confirmed change stays visible.

### Left out

- Two pages keep their own message when the person may not open them: an integration's notifications, and creating a notification definition for an integration. They need a combination of permissions that is not about the integration itself, and the message names it. Both use `ItemUnavailable` for the integration.
- Older behaviour when an address changes to another item of the same type while the page stays open. An integration's runs, schedules, connections and settings pages read their integration only when they open, and the connection, schedule, module, role, user and notification definition pages can show a slow earlier answer. The run page had the same fault, and there it was easy to reach: opening the new run after a retry could end with the old run's details above the new run's buttons. It is fixed. The other pages need the same guard in a later package. A search found no link from one of the first four pages to the same page of another integration. This package does not change it.
- An id that `ItemLink` does not accept, such as one with a colon, gives plain text instead of a link. Runtime ids are chosen by whoever enrols the runtime and are not checked for this.
- The Entra directory pages have an id in their address, but they search an outside directory and are not about one item.
- The stored action address of the built-in notification stays until notifications carry item links.
- Messages after a failed action, such as a refused save, still use the server's text.

## 2. Properties and controls

| Property | Control |
|---|---|
| Every page with an id in its address shows the right message for 404, 403, 500 and no answer, once, without server text | `ItemPagesUnavailableTests`, which also fails for a new page that is not listed |
| Each message offers the right way on, and never a list outside the person's menu | `ItemUnavailableRenderTests`, `ItemListEntryTests` |
| Each server answer, network fault, timeout and unreadable answer has one outcome | `ManagementClientItemReadTests` |
| A part that cannot be read leaves the item on screen, and an action's result survives a failed reload | `ItemPagesPartialReadTests` |
| "Go back" leads to the last page that had something to show | `ItemUnavailableRenderTests` |
| Server code writes no page address, apart from five named files | `ServerPageAddressGuardTests` |
| Every item type and linkable page has an address | `NavigationRegistryTests`, `NavigationLinksTests` |

## 3. Local runs

All on 30 December 2026, one at a time.

| Suite | Version | Result |
|---|---|---|
| Browser, on a fresh clone | `212ee086` | 396 passed, 5 skipped |
| UI client | `658492d3` | 695 passed |
| UI shared | `05bae5fd` | 1,707 passed |
| Architecture | `05bae5fd` | 39 passed |
| Unit | `05bae5fd` | 6,832 passed, 4 skipped |

`05bae5fd` includes SDK-8.2b at `c42e852f`. Only UI client tests changed between it and `212ee086`. After that, `658492d3` changed two pages and one test file. The integration and end-to-end projects were not built locally. The repository's checks build and run them.

## 4. Independent review

A first review read the code at `57574ed0` before it was compiled and asked for changes.

| Finding | Outcome |
|---|---|
| 1 (blocking) A refused or failed part hid an item that had been read | Fixed, tested |
| 2 "Go back" could lead to the page before the right one, or to a refused page | Fixed, tested |
| 3 A failed schedules read looked like "no schedules" | Fixed, tested |
| 4 An action's result disappeared when the reload after it failed | Fixed, tested for runs |
| 5 Moving between items on one open page | The regression is fixed. Older behaviour is listed under "Left out" |
| 6 A run's refused actions or timeline gave the wrong message | Fixed |
| 7 Test gaps | Partial reads, recovery after Retry, no answer and an explicit list of forwarding pages added |
| 8 The record overstated coverage | Corrected under "Left out" |
| 9 Some runtime ids give no link | Listed under "Left out" |
| 10 Where the test email's button leads | Corrected in section 1 |

A second review read `51c1ca65` and accepted it, on condition that the browser suite and the repository's checks pass. It named six smaller points.

| Finding | Outcome |
|---|---|
| A With polling on, an action's result disappeared at the next redraw | Fixed |
| B An integration's notifications page showed failed reads as empty lists | Fixed, tested |
| C A slow answer about one run could replace the next run | Fixed on the run page, tested. The other pages are listed under "Left out" |
| D Test gaps | Tests added for B, C, E and F. Not tested: the kept message on the integration, module and schedule pages, refused actions or timeline of a run, and a refused user list on an integration's notifications page |
| E A page that recovered could not be gone back to | Fixed, tested |
| F The notification definition page read everything twice when it opened | Fixed, tested |

A last check read `212ee086` and asked for one more fix. The new guard on the run page let a poll overtake a refresh or an action, and the page was then not drawn again. A poll now waits while something else is loading, and the page is drawn after each poll. Before this package a poll read the run but did not show the change by itself. The integration's notifications page also says when its routing data could not be read.

## 5. Evidence

The run records are kept with the project's delivery evidence, outside this repository.

## 6. Pull request and closure

| | |
|---|---|
| PR | #60, head `a5ec6573ab90d54a5b3e3de5d1de0159fc97c53e`, base `59ee224c` |
| Required checks at the PR head (run 52872807663) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `47c4186127a030461ba668252cd31b6411d21f03` (2026-12-31) |
