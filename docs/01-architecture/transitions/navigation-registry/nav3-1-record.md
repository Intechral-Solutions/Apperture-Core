# NAV-3.1: the breadcrumb trail and Back buttons

| | |
|---|---|
| Status | `merged` (PR #62, 2026-12-31) |
| Owner / implementer | Product owner / Claude |
| Scope source | [Program gate](../../rc1-program-gate.md), section 6.11 |

## 1. What changed

- **The trail shows how the person got here.** A slash means "inside" and an arrow means "opened from". `NavigationTrail` holds the rules and `ManagementBreadcrumbResolver` draws the result.
- **Where a page belongs comes from the page list.** About one hundred hand-written address matchers are gone. `NavigationRegistry` now also says which pages are forms (`IsAction`), which menu heading sits above a page (`BreadcrumbHeading`), which page is an area's own page (`IsAreaHome`) and which pages show no trail (`HasTrail`).
- **The address carries the trail** in the query parameter `trail`. It holds item types, page keys and ids, separated by `~~`. It never holds a name or an address. An unknown, damaged or repeated entry is left out.
- **One shared link.** Pages use `TrailLink`, or `DrillInLink` and `ItemLinkAnchor`, which wrap it. Code that opens a page uses `Nav.FollowTo`. Menus, search, the notification bell and sign-in pages keep plain links and start afresh.
- **Real names.** `ItemNameService` reads each earlier item with the person's own permission. An item they may not see shows its type without a link. A deleted item drops out. When a name cannot be read, the trail shows the type, or a customer's key, and keeps the link.
- **The current page is the last crumb.** Before, the trail ended at its parent.
- **Back buttons are gone** from every page inside the application, with a few links that repeated the crumb above them.
- **After a launch** the run takes the form's place in the browser history, so Back does not reopen a form that was sent.
- **On a phone** the trail shrinks to the nearest link.
- The earlier mechanism for one origin (demo customer to run) is deleted: the context catalog, the return context and its "Back to customer" button.

### Where the pages now sit

- The attention pages and notifications sit under Config, below the heading "Attention".
- The Entra directory pages sit under Entra tenants, and the dashboard editing pages under Developer & internal.

### Choices made while building

- A trail keeps at most five contexts, the current one included. The current one and the one before it are always shown. A button with an ellipsis shows the others in place.
- Moving from one list to another without an item involved starts afresh.
- An earlier crumb leads to the page or tab, without the filters that were set there. The browser's Back button keeps them.
- An address with the old `from` and `fromKey` values still opens, without its origin.
- An id that `ItemLink` does not accept, such as one with a colon, is left out of the trail.
- The step-up sign-in on the user page returns without the trail.
- A runtime is shown by its type, because it has no name.
- After a launch the run is reached with a button, not a link, so that it replaces the form. It cannot be opened in a new tab from there.
- Each earlier item costs one read the first time it appears. The name is read again after the person visited the item.

## 2. Properties and controls

| Property | Control |
|---|---|
| Every rule of section 6.11, followed link by link | `NavigationTrailTests` |
| Every page has a trail that starts at its area, and a page about one item has a container | `NavigationTrailTests`, `NavigationRegistryTests`. A new page needs a container or a place in the list of top-level pages |
| Pages open pages with the shared link and have no Back link of their own | `PageLinkSourceTests`, which names each file that may use a plain link or start afresh |
| A damaged, unknown or outside entry never becomes a link | `NavigationTrailTests` |
| Names follow the person's own permission, and every kind of item except runtimes and their shutdown requests has a name to read | `TrailRenderTests` |
| A screen reader hears "opened from", and earlier contexts open in place | `TrailRenderTests` |
| The trail in the running application: links, a reload, the way back and a phone | `BreadcrumbTrailBrowserTests` |
| The area link still follows the person's menu | `TopBarAreaLinkRenderTests` |

## 3. Local runs

All on 31 December 2026, one at a time, at `59170aaa`. It holds INP-1.2 as it was merged (`683f6d75`). Only documents changed after it.

| Suite | Result |
|---|---|
| Browser, on a fresh clone | 397 passed, 5 skipped |
| UI client | 734 passed |
| UI shared | 1,718 passed |
| Architecture | 39 passed |
| Unit | 6,901 passed, 4 skipped |

The integration and end-to-end projects were not run locally. The repository's checks build and run them.

## 4. Independent review

A first review read `347c7017` and asked for changes.

| Finding | Outcome |
|---|---|
| 1 (blocking) Two hidden items on the same tab got the same key, which stops the application | Fixed, tested |
| 2 A hidden customer showed its key instead of its type | Fixed, tested |
| 3 A new page without a container passed the checks | Fixed: top-level pages are listed |
| 4 Most kinds of item had no test for their name | A test compares the readers with the page list. It does not run each reader |
| 5 A name that arrived during a navigation could leave the next trail without names | Fixed, not tested: the moment is too short to reproduce |
| 6 An answer from before a visit could bring an old name back | Fixed, tested |
| 7 The ellipsis button lost the keyboard focus | Fixed, tested |
| 8 "View all" in the notice about a view dropped the trail | Fixed |
| 9 The source check let every replacing navigation pass | Fixed: files are named |
| 10 The launched run is a button, not a link | Kept, see section 1 |

A second look at the fixes, up to `9ce5edf9`, accepted them. It named three optional points. A name is now asked for again after an unexpected fault. Left for NAV-3.2: an opened trail folds when a filter changes, and the trail shows no outline when it receives the focus from the ellipsis button.

## 5. Evidence

The run records are kept with the project's delivery evidence, outside this repository.

## 6. Pull request and closure

| | |
|---|---|
| PR | #62, head `de8cde32cf984990a9c9bb64e3bbf8afa84c8a9f`, base `54c3ff5a` |
| Required checks at the PR head (run 52958875760) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `e415811142b08e9aebf93cbe5684a1088ba1c8c0` (2026-12-31) |
