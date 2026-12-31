# NAV-3.1: the breadcrumb trail and Back buttons

| | |
|---|---|
| Status | `in progress`: built and tested locally, not merged |
| Owner / implementer | Product owner / Claude |
| Scope source | [Program gate](../../rc1-program-gate.md), section 6.11 |

## 1. What changed

- **The trail shows how the person got here.** A slash means "inside" and an arrow means "opened from". `NavigationTrail` holds the rules and `ManagementBreadcrumbResolver` draws the result.
- **Where a page belongs comes from the page list.** About one hundred hand-written address matchers are gone. `NavigationRegistry` now also says which pages are forms (`IsAction`), which menu heading sits above a page (`BreadcrumbHeading`), which page is an area's own page (`IsAreaHome`) and which pages show no trail (`HasTrail`).
- **The address carries the trail** in the query parameter `trail`. It holds item types, page keys and ids, separated by `~~`. It never holds a name or an address. An unknown, damaged or repeated entry is left out.
- **One shared link.** Pages use `TrailLink`, or `DrillInLink` and `ItemLinkAnchor`, which wrap it. Code that opens a page uses `Nav.FollowTo`. Menus, search, the notification bell and sign-in pages keep plain links and start afresh.
- **Real names.** `ItemNameService` reads each earlier item with the person's own permission. An item they may not see shows its type without a link. A deleted item drops out. When a name cannot be read, the trail shows the type and keeps the link.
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
- Each earlier item costs one read the first time it appears. The name is read again after the person visited the item.

## 2. Properties and controls

| Property | Control |
|---|---|
| Every rule of section 6.11, followed link by link | `NavigationTrailTests` |
| Every page has a trail that starts at its area, and a page about one item has a container | `NavigationTrailTests`, `NavigationRegistryTests`. Both fail for a new page without a place |
| Pages open pages with the shared link and have no Back link of their own | `PageLinkSourceTests`, which names each file that may use a plain link |
| A damaged, unknown or outside entry never becomes a link | `NavigationTrailTests` |
| Names follow the person's own permission | `TrailRenderTests` |
| A screen reader hears "opened from", and earlier contexts open in place | `TrailRenderTests` |
| The trail in the running application: links, a reload, the way back and a phone | `BreadcrumbTrailBrowserTests` |
| The area link still follows the person's menu | `TopBarAreaLinkRenderTests` |

## 3. Local runs

RUNS

## 4. Independent review

REVIEW

## 5. Evidence

The run records are kept with the project's delivery evidence, outside this repository.

## 6. Pull request and closure

The pull request, its checks and the merge are recorded here after the merge.
