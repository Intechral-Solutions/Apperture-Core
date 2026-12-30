# NAV-2.7: messages for an item that cannot be opened

| | |
|---|---|
| Status | `in progress`, not built, tested or reviewed |
| Owner / implementer | Product owner / Claude |
| Scope source | [NAV-2.0 design gate](nav2-design-gate.md), section 9 and fact 7 |

## 1. What changed

- **One message.** Every page about one item uses `ItemUnavailable` when the item is missing, not permitted or could not be read. The message never names the item and never shows the server's own text. It offers the item's list, the previous page or Retry.
- **Typed reads.** The client's single-item reads return `ItemRead<T>` with `Found`, `Missing`, `Forbidden` or `Failed`. They throw only when the caller cancels. A missing sign-in counts as `Failed`; the sign-in recovery handles it.
- **A changed item.** `ItemChangedNotice` is the layout for a feature that opens an item in an unexpected state. No feature uses it yet.
- **No page addresses from the server.** Inventory, application resources, control center, control activity and dashboard results carry a `LinkTarget`, which names an item or a page. The client finds the address. These response fields changed: `href` became `link`, `navigationHref` became `navigationLink`, and `detailLink` is now an object.
- The test email's button leads to the application's own address, not to a page in it. Without a configured address there is no button.
- `BuildCreateConnectionHref` is deleted.

### Additions to the design gate

- Item type `runtime_instance`. The control center links to the page that lists one runtime's shutdown requests.
- The id of a `shutdown_request` link is the runtime's id and the request's id joined with `~`, because the page needs both.
- The page of a shutdown request says that the request is no longer available when the runtime's list does not hold it. Before, it showed the list with nothing highlighted.
- The user page keeps the user on screen below the message when only a reload fails, so a confirmed change stays visible.

### Left out

- The Entra directory pages have an id in their address, but they search an outside directory and are not about one item.
- The stored action address of the built-in notification stays until notifications carry item links.
- Messages after a failed action, such as a refused save, still use the server's text.

## 2. Properties and controls

| Property | Control |
|---|---|
| Every page with an id in its address shows the right message for 404, 403 and 500, once, without server text | `ItemPagesUnavailableTests`, which also fails for a new page that is not listed |
| Each message offers the right way on, and never a list outside the person's menu | `ItemUnavailableRenderTests`, `ItemListEntryTests` |
| Each server answer, network fault, timeout and unreadable answer has one outcome | `ManagementClientItemReadTests` |
| Server code writes no page address, apart from five named files | `ServerPageAddressGuardTests` |
| Every item type and linkable page has an address | `NavigationRegistryTests`, `NavigationLinksTests` |

## 3. Local runs

None yet.

## 4. Independent review

Not started.

## 5. Evidence

Recorded here after the review.

## 6. Pull request and closure

The pull request, its checks and the merge are recorded here after the merge.
