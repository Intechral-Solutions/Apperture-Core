# Module Authoring Guide

This guide is for developers building **Apperture modules**: workflow-centric packages that contribute definitions, step handlers, and manifest metadata to a single-tenant instance. It documents **shipped** SDK behavior only. For copyable handler snippets, see [execution-contract-handler-patterns.md](./execution-contract-handler-patterns.md).

## Related documentation

| Document | Purpose |
|----------|---------|
| [.ai/playbooks/module-sdk.md](../../.ai/playbooks/module-sdk.md) | Short project playbook index |
| [module-manifest-spec.md](./module-manifest-spec.md) | Manifest schema (permissions, signals, procedures, governance) |
| [module-types.md](./module-types.md) | Module type taxonomy — placeholder |
| [ADR-0038](../02-decisions/ADR-0038-platform-signals-sdk-conventions.md) | Platform signals taxonomy and conventions |
| [Epic 103A plan](../02-decisions/Epic103A-Platform-Signals-SDK-Stabilization-Implementation-Plan.md) | Signals SDK implementation status |
| [SDK-6A design](../superpowers/specs/SDK-6A-Integration-Sdk-Contract-Consolidation.md) | Integration SDK contract boundary (`Apperture.ModuleSdk.Integration`) |
| [SDK-6A inventory](../audits/sdk6a-integration-sdk-contract-inventory.md) | Contract inventory and platform leakage audit |
| [integration-testing-guide.md](./integration-testing-guide.md) | Fast module procedure/workflow testing without full Aspire |
| [platform-signal-catalog.md](../01-architecture/platform-signal-catalog.md) | Event types, implementation status, template allowlists |
| [runtime-connection-resolution.md](../01-architecture/runtime-connection-resolution.md) | Slots, bindings, connection resolution |
| [epic77-notification-system-backlog.md](../03-operations/epic77-notification-system-backlog.md) | Notification system limitations |
| [ADR-0022 / ADR-0023](../02-decisions/) | Declared execution result contracts |

**Reference modules in this repo:**

- `Sample.HelloWorld` — minimal workflow, operation, procedures, manifest signals, harness-friendly emit/log/telemetry demo
- `Sample.FileImport` — portable CSV import demo (SDK-2/3C): embedded fixtures, process-local inspection store + durable platform operation items, partial-failure signals, settings contributor. See [SDK-2 design](../superpowers/specs/SDK-2-Sample-FileImport-Demo.md).
- `Sample.ApiPolling` — portable API-style sync demo (SDK-5A): embedded JSON snapshots, fake API client, process-local incremental state, durable operation items, sync.* signals. See [SDK-5A design](../superpowers/specs/SDK-5A-Sample-ApiPolling-Demo.md).
- `Proof.CampusNexus.StudentReview` — integration-scoped slots (Campus Nexus + SQL), procedures, operational logs (no manifest signals)

### Runtime-visible naming (sample/demo content)

Engineering track IDs (`SDK-5A`, `BDS-3`, `Epic 121`, …) belong in docs, ADRs, audits, and this guide’s cross-references. They must **not** appear in:

- Module / procedure / workflow **display names** shown in Management UI
- Integration display names you create while demoing
- Notification definition titles/descriptions/templates
- Fixture business names and other seeded operator-visible strings
- Settings labels/help text

Prefer product-like names: `Sample File Import`, `Sample API Polling`, `Demo Customers`, `Customer Import`, `Import completed with errors`. See [AGENTS.md](../../AGENTS.md) non-negotiable #6 and [.ai/playbooks/anti-patterns.md](../../.ai/playbooks/anti-patterns.md).

### Sample.FileImport (SDK-2 + SDK-3C + SDK-4A)

**Purpose:** Contract-validation sample for file-ingest modules. Proves fixture selection, multi-step import workflow, module-local per-row outcomes, fail-loud summary signals, and durable platform operation itemization (SDK-3C) without external files.

**How to run:** Create a `Sample.FileImport` integration (or use an existing one). Launch procedure `Sample.FileImport.procedures.import` with `fixtureId`. Optional `strictMode` overrides `strictModeDefault`. Platform schedules can target workflow `Sample.FileImport.Import`.

**Fixture ids:**

| Id | Expected path |
|----|---------------|
| `customers-valid` | All rows succeed → `import.completed` + succeeded operation items |
| `customers-mixed` | Partial success → `import.completed.with.errors` + mixed items |
| `customers-invalid-structure` | Parse hard-fail before row processing; no groups/items; signal may not emit |
| `customers-all-bad` | Valid header, all rows fail → outcomes + failed group + `import.failed` |

**Settings (integration-scoped):** `strictModeDefault`, `maxRowsPerImport`, `failOnFirstError` (no secrets).

**Signals:** `import.completed`, `import.completed.with.errors`, `import.failed` — exactly one per completed batch. Payload includes fixture/batch/`operationGroupId` and counts. (Dotted signal names; underscores are not catalog-valid.)

**Outcome stores:**

* `IImportOutcomeStore` (in-memory) — **process-local** inspection aid; not restart-durable.
* Platform `context.Signals.OperationItems` — durable run-attached `OperationGroup` / `OperationItem` for SDK-3B APIs and SDK-3D UI. `operationKind=file_import`; failed rows set `isRetryable` with safe metadata (`fixtureId`, `rowNumber`) for SDK-4A retry. **SDK-7 / BDS-2:** attach `SharedRecordIdentity(SharedRecordTypes.Customer, key)` via `OperationItemReporting.BuildAppendRequest(..., sharedRecord:)` — do **not** handcraft `recordType`/`businessKey`. Platform persists metadata + normalized columns. `SubjectKey` = external id, `DisplayLabel` = human name (else email/id).

**Demo keys (BDS-2):** Shared `C-*` customer keys with `Sample.ApiPolling` (`C-001`/`C-002` overlap; `C-003` FileImport-only; `C-100` intentional email/status conflict vs ApiPolling; see [bds2-closure](../audits/bds2-closure.md)).

**Notification seed:** Built-in definition for `import.completed.with.errors` (HelloWorld-sized). Subscribe to validate partial-failure → notification path.

### Sample.ApiPolling (SDK-5A + SDK-5B)

**Purpose:** Contract-validation sample for scheduled/API-style sync. Complements FileImport (one-shot import) by proving repeatable polling, incremental compare, external IDs, change classification, and sync summary signals — with zero HTTP/Azure/OAuth setup.

**How to run:** Create a `Sample.ApiPolling` integration. Launch procedure `Sample.ApiPolling.procedures.poll` with required `snapshotId`. Optional `resetState`, `strictMode`, `failOnRecordError`. Platform schedules can target workflow `Sample.ApiPolling.Poll`.

**Snapshot ids:**

| Id | Expected path |
|----|---------------|
| `snapshot-initial` | First poll → all `new` → `sync.completed.with.changes` |
| `snapshot-changes` | After initial → `new`/`updated`/`unchanged` → `sync.completed.with.changes` |
| `snapshot-errors` | Mix of valid + invalid → failed retryable items → `sync.completed.with.errors` (or `sync.failed` under strict) |
| `snapshot-deletions` | After initial → tombstone + missing → `deleted` classifications |
| `snapshot-empty` | Empty page (edge case) |

**Settings (integration-scoped):** `pageSize`, `maxRecordsPerSync`, `includeDeleted`, `failOnRecordError`, `strictModeDefault` (no secrets).

**Signals:** `sync.completed`, `sync.completed.with.changes`, `sync.completed.with.errors`, `sync.failed` — exactly one per completed poll. Payload includes snapshot/`operationGroupId` and change counts.

**State stores (SDK-5B):**

* `IApiPollingDurableLastSeenStore` / SQL (`Sample.ApiPolling.Persistence`) — **restart-durable** last-seen fingerprints + sync summary, scoped by integration id. Tables `ApiPollingSyncStates` / `ApiPollingKnownRecords`. This is a **sync watermark**, not a business entity store.
* `HybridApiPollingStateStore` (Worker Host) — durable last-seen + process-local in-flight batch/classifications.
* `InMemoryApiPollingStateStore` — harness/unit tests (full process-local).
* Platform `context.Signals.OperationItems` — durable per-run history (`operationKind=api_poll`). **SDK-7 / BDS-2:** attach `SharedRecordIdentity(SharedRecordTypes.Customer, key)` via `BuildAppendRequest` (same contract as FileImport; modules do not reference each other).

**Demo keys (BDS-2):** Snapshots use shared `C-*` keys with FileImport (`C-001`/`C-002` overlap; `C-400` ApiPolling-only; `C-100` intentional conflict vs FileImport `customers-mixed`). Sync watermark remains **not** a business entity store.

**Watermark commit rule:** ProcessChanges stages last-seen mutations; Complete **commits** only for `Succeeded` / `CompletedWithErrors`, and **discards** on `Failed` (strict / all-failed) so failures do not poison incremental state.

**Per-item retry (SDK-5C):** Failed items with `IsRetryable=true` and metadata `snapshotId` + `sequence` (+ `includeDeleted`) can be retried via the SDK-4 Run Detail path. Child run uses `retryMode`, writes `api_poll_retry` with one item linked by `retryAttemptId` / `parentOperationItemId`. Success upserts **only that record** into durable last-seen; failure does not advance watermark. Parent item Status/Error immutable. Items written before SDK-5C (missing `sequence`) are blocked from retry.

**Notification seed:** Built-in definition for `sync.completed.with.errors`.

**Deferred:** Retry-all / batch retry, Systems/Services, shared business entity store, live HTTP/OAuth, module `.Ui`.

## Operation itemization (SDK-3A)

**Purpose:** Platform-durable **operation groups** and **operation items** for business-facing outcome history (rows, records, files)—not merely run-log lines. Workflow **step instances** remain supporting platform diagnostics.

**Hybrid model:** Platform owns SQL tables `OperationGroups` / `OperationItems`. Modules write through `IOperationItemWriter` on `context.Signals.OperationItems`.

**Writer lifecycle (append-oriented):**

1. `BeginGroupAsync(operationKind, sourceLabel?)` — requires platform `RunId` on the step context  
2. `AppendItemAsync(...)` — subject key, display label, status, bounded change summary / metadata  
3. `CompleteGroupAsync(...)` — terminal group status + counts (`Succeeded` / `CompletedWithErrors` / `Failed`)

**Shared-record identity (SDK-7) + business metadata (BDS-2/BDS-3):** Prefer typed `SharedRecordIdentity` / `SharedRecordTypes.Customer` on `BuildAppendRequest` — the platform validates, writes `recordType`/`businessKey` metadata, sets `SharedRecordType`/`SharedBusinessKey` columns, and aligns `SubjectKey`. Do not manually construct shared-identity metadata keys. Remaining camelCase keys (`displayName`, `changeKind`, `observedAt`, plus safe `email`/`status`) remain module metadata. Prefer human-facing `DisplayLabel` (name) with opaque `SubjectKey` (external id). Cross-integration lookup is application-internal (`ISharedRecordReferenceQueryService`) — not a Management API in SDK-7. This is **identity + demo projection only** — not a platform `BusinessRecord` entity ([sdk7](../audits/sdk7-cross-integration-shared-record-identity-lookup.md)). Demo read API: `GET /api/demo/business-records/customers` ([bds3](../audits/bds3-demo-business-record-projection.md)). Management Client: `GetDemoCustomerRecordsAsync` / `GetDemoCustomerRecordAsync` ([bds4](../audits/bds4-demo-business-record-client-api-polish.md)). UI: `/demo/customers` ([bds5](../audits/bds5-demo-customers-surface.md)).

**Safety rules:** No secrets; no raw files; no silent truncation; JSON fields bounded (see `OperationItemizationBounds`). Missing `RunId` or unregistered store fails loudly.

**Retry fields:** `IsRetryable`, `RetryCount`, `LastAttemptedAtUtc` persist on items. Parent **Status / ErrorCode / ErrorMessage are immutable** across retries (SDK-4A only bumps counters).

**Relation to Sample.FileImport (SDK-2/3C/4A):** Process-local `IImportOutcomeStore` remains a sample inspection aid. FileImport writes durable platform items via `context.Signals.OperationItems`. **SDK-4A** retries one failed row by starting a child run in `retryMode` using metadata `fixtureId` + `rowNumber` (no raw CSV storage).

**Persistence:** Host registers `AddOperationItemizationPersistence()` (Worker Host + Management Host). Migrations: `20260715180000_Sdk3A_OperationItemization` (`OperationGroups` / `OperationItems`), `20260716160000_Sdk4A_OperationItemRetryAttempts`. Unit coverage uses in-memory stores; SQL round-trip is `OperationItemizationSqlServerTests` (soft-skips without `APPERTURE_TEST_SQL_*`).

**Read APIs (SDK-3B):** Management exposes:

* `GET /api/runs/{runId}/operation-groups` — group summaries for the run  
* `GET /api/runs/{runId}/operation-groups/{groupId}/items?status=&retryableOnly=&q=&skip=&take=` — paged items  

Same run-read authorization as run detail/timeline. Missing run → 404; no groups/items → empty 200. Client: `GetRunOperationGroupsAsync` / `GetRunOperationGroupItemsAsync`. Run detail includes optional `operationItemization` summary (`groupCount`, `failedItemCount`, `skippedItemCount`, `hasOperationItems`) — **not** full item lists.

**Per-item retry (SDK-4A/4B/4C):**

* Durable append-only `OperationItemRetryAttempts` (status: `Requested` → `Dispatched` → `Succeeded`/`Failed`, or `Blocked`)
* Module contract: `IOperationItemRetryHandler` (`Evaluate` + `BuildStartPlan`). Platform does **not** infer retry for modules without a handler. FileImport registers `FileImportOperationItemRetryHandler`.
* `POST /api/runs/{runId}/operation-items/{itemId}/retry` — body `{ "idempotencyKey": "...", "reason": "..." }`. Same-key replay returns the existing attempt/child run (after lazy reconciliation). Authz: execute-equivalent (`IWorkflowRunRetryAuthorizationService` / `workflow.execute`), **not** read-only.
* `GET /api/runs/{runId}/operation-items/{itemId}/retries` — list attempts; **SDK-4B** reconciles `Dispatched` attempts against child run/item outcomes before returning
* Child run: `RetryOfRunId` = original run; start idempotency key derived from item + client key; parameters include `retryMode`, `retryRowNumber`, `fixtureId`, `parentOperationItemId`, `retryAttemptId`
* FileImport retry child items store `retryAttemptId` + `parentOperationItemId` in safe metadata (no raw CSV)
* Reconciliation (`IOperationItemRetryReconciliationService`): explicit + idempotent; also best-effort after Worker completes a child run. Mapping: child item Succeeded→attempt Succeeded; Failed/Skipped→Failed; child run failed/cancelled/missing items→Failed with clear codes; active child run stays Dispatched. Never fake success.
* Parent item **Status/ErrorCode/ErrorMessage immutable**; `RetryCount` / `LastAttemptedAtUtc` may bump on dispatch
* **SDK-4C UI:** Run Detail itemization panel shows Retry for failed+retryable items (optional reason, client idempotency key, in-flight guard), “Not retryable” for other failed items, retry attempt history with child-run links. Retry-all remains deferred.

**Deferred:** Retry-all / batch retry / policies / scheduled retry. **SDK-5C:** `Sample.ApiPolling` also registers `ApiPollingOperationItemRetryHandler` — retries one failed record by `snapshotId` + `sequence` (reload embedded snapshot); child group `api_poll_retry`; durable watermark updates **that one record only** on success.

**Run Detail panel (SDK-3D + SDK-4C + BDS-2):** Management UI hosts `RunOperationItemizationPanel` on `/runs/{runId}` below the run summary band and above forensics. Section title: **Affected records**. Operators see group kind/source/status/counts, expand to paged items (default page size 50), status filters (All / Failed / Succeeded / Skipped), failed-first ordering when viewing All, metadata behind disclosure, and per-item retry for eligible failures. Empty state when no groups. Section-level errors do not break the rest of Run Detail.

**Audit:** [sdk3-itemized-operation-model-design-audit.md](../audits/sdk3-itemized-operation-model-design-audit.md) · [sdk4-per-item-retry-design-audit.md](../audits/sdk4-per-item-retry-design-audit.md)  
**Plans:** [SDK-3B](../superpowers/plans/2026-07-15-sdk3b-operation-itemization-read-apis.md) · [SDK-3C](../superpowers/plans/2026-07-15-sdk3c-fileimport-operation-itemization.md) · [SDK-3D](../superpowers/plans/2026-07-15-sdk3d-run-detail-operation-itemization-panel.md) · [SDK-4A](../superpowers/plans/2026-07-16-sdk4a-operation-item-retry-dispatch.md) · [SDK-4B](../superpowers/plans/2026-07-17-sdk4b-retry-attempt-outcome-reconciliation.md) · [SDK-4C](../superpowers/plans/2026-07-17-sdk4c-run-detail-per-item-retry-ui.md)

---

## 1. What a module is

An Apperture **module** packages **workflow definitions** and **step implementations** for one product area. The runtime executes steps in order according to the workflow graph; modules do not schedule work directly or use a message bus.

| Concept | Module role |
|---------|-------------|
| Workflows | Declare step names and category; handlers implement each step |
| Operations | Optional single-step executables mapped to one handler |
| Procedures | Optional integration-scoped launch wrappers with parameter forms |
| Manifest | Permissions, signals, governance, connector documentation |

### Deployment assumption

**One module per compute process** is the intended deployment model (on-prem worker or cloud Function App). A dev worker may register **multiple** `IModule` instances for testing; production should still run one primary module per process.

### What modules can contribute

- Workflow definitions (`IWorkflowDefinitionProvider` / `IModule.GetDefinitionsAsync`)
- Step handlers (`IModuleStepHandlerRegistrar`)
- Operations (`IOperationDefinitionProvider`)
- Manifest: permissions, **signals**, procedures, governed resources/actions, connector definition documentation
- Optional menu links (`IModuleNavigationProvider`) merged into Control Panel menus when the module is enabled

### What modules should not own

- Sending email or invoking notification orchestrators
- Writing operational outcomes to `IAuditService` (audit is for governance actions)
- Storing or transporting connection secrets in workflow parameters or event payloads
- Emitting **platform** run lifecycle types (`apperture.execution.run.completed`, `apperture.execution.run.failed`, `apperture.execution.run.held`) — the platform owns those
- Custom Management UI panels (`.Ui` projects are not loaded by the shell today)
- Message-bus-style orchestration or implicit handlers

---

## 2. Module anatomy

### Project layout

| Project | Required | Role |
|---------|----------|------|
| `{Name}.Module` | Yes | `IModule`, handlers, manifest |
| `{Name}.Contracts` | Optional | Shared DTOs/constants |
| `{Name}.Persistence` | Optional | Module-owned SQL/EF adapters kept out of the integration-authoring assembly |
| `{Name}.Ui` | Optional | Placeholder only today — not composed into Management UI |

**SDK boundary rule:** Integration-authoring projects should reference `Apperture.ModuleSdk.Integration` and `Apperture.ModuleSdk.Abstractions`, not `Apperture.Core.Application`, EF Core packages, `AppertureDbContext`, or platform host implementations. Proof and Unisa now follow this split by keeping worker-facing authoring code in the module project and SQL adapters in their `.Persistence` projects.

### Module class

Implement `IModule` at minimum:

```csharp
public sealed class MyModule : IModule, IModuleStepHandlerRegistrar
{
    public ModuleManifest GetManifest() => /* ... */;

    public async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
        CancellationToken cancellationToken = default)
    {
        yield return /* WorkflowDefinition */;
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public void RegisterStepHandlers(IStepHandlerRegistry registry) { /* ... */ }
}
```

Optional interfaces:

| Interface | Purpose |
|-----------|---------|
| `IOperationDefinitionProvider` | Direct operations (`GetOperationsAsync`) |
| `IModuleStepHandlerRegistrar` | Register `(moduleId, stepName)` → `IStepHandler` |
| `IModuleNavigationProvider` | Add Control Panel menu items (href + domain label) |

Optional base: `ModuleBase` in `Apperture.ModuleSdk` provides default `BuildDescriptorAsync`.

### Manifest

`GetManifest()` returns `ModuleManifest` (`Apperture.ModuleSdk.Abstractions`). See [section 3](#3-manifest-authoring).

### Operations, procedures, and steps

| Concept | Type | How it runs |
|---------|------|-------------|
| **Step** | `IStepHandler` | Registered per `(moduleId, stepName)`; invoked by workflow executor |
| **Workflow** | `WorkflowDefinition` | Ordered `StepNames`; durable multi-step orchestration |
| **Operation** | `OperationDefinition` | Single step: `OperationDefinition.Name` = handler step name |
| **Procedure** | `ModuleProcedureDeclaration` | Integration-scoped launch of a workflow or operation via Management API/UI |

### Signal declarations

`ModuleManifest.Signals` lists `ModuleSignalDeclaration` entries. At worker/Management startup, `ModuleSignalManifestValidator` builds `IModuleSignalRegistry`. Handlers emit using the **short signal name**; the platform resolves the full event type.

---

## 3. Manifest authoring

### Required fields

| Field | Rule |
|-------|------|
| `Id` | Unique module identifier (e.g. `Sample.HelloWorld`) |
| `Name` | Display name |
| `Version` | Semantic version string |
| `Description` | Human-readable summary |

### Optional contributions (code)

Full field and validation reference: [module-manifest-spec.md](./module-manifest-spec.md).

`ModuleManifest` also supports:

- `Permissions` — `ModulePermissionDeclaration` (action, resource type, display name, description, and optionally sensitivity and step-up). The name and description are what operators read in the role editor
- `Signals` — platform event declarations (declare before emit)
- `Procedures` — integration-scoped operator launch surface
- `GovernedResources` / `GovernedActions` — extended governance catalog
- `ConnectorDefinitions` — documentation/tooling only (runtime registration is host-driven)

> **Future:** JSON configuration schema on the manifest for UI-driven module config — see [module-manifest-spec.md](./module-manifest-spec.md). Signal, procedure, and governance fields are specified there.

### Example (HelloWorld)

```csharp
public ModuleManifest GetManifest() => new(ModuleId, "Hello World", "1.0.0", "Validate → DoWork → Complete")
{
    Permissions =
    [
        new ModulePermissionDeclaration(
            "workflow.execute", "WorkflowInstance",
            "Run Hello World workflows",
            "Run the workflows provided by the Hello World module.",
            PermissionSensitivity.Elevated),
        new ModulePermissionDeclaration(
            ActionConstants.OperationExecute, ResourceTypeConstants.OperationDefinition,
            "Run Hello World operations",
            "Run the operations provided by the Hello World module.",
            PermissionSensitivity.Elevated)
    ],
    Signals =
    [
        new ModuleSignalDeclaration(
            "demo.completed",
            "Demo completed",
            "Emitted when Complete runs with emitDemoPlatformEvent=true.",
            "info",
            RequiredDataProperties: ["message"])
    ],
    Procedures =
    [
        new ModuleProcedureDeclaration(
            "Sample.HelloWorld.procedures.greet",
            "Greet",
            "Runs HelloWorld with a name in operator output.",
            Category: "Demo",
            ProcedureLaunchKind.Workflow,
            DefinitionId.Value,
            """{"fields":[{"key":"name","type":"string","required":true,"label":"Name"}]}""")
    ]
};
```

### Signal validation rules

Enforced at startup by `ModuleSignalManifestValidator`:

| Rule | Detail |
|------|--------|
| Signal `Name` | Pattern `[a-z0-9]+(\.[a-z0-9]+)*` (e.g. `demo.completed`, `sync.failed`) |
| `DisplayName` / `Description` | Non-empty |
| `DefaultSeverity` | One of `critical`, `error`, `warning`, `info` |
| `RequiredDataProperties` | camelCase property names (`message`, `failureCode`); no duplicates |
| Full event type | `apperture.module.{normalizedModuleId}.{signalName}` must be unique across all modules in the host |

Full type format: `ModulePlatformEventTypes.Format(manifest.Id, signalName)` (module id segments lowercased in the type string).

### Launch inputs (operations and procedures)

Describe what a procedure asks for once, as a class. The launch form, the server check and the running step all use that class:

```csharp
[InputSpec("My.Module.import")]
public sealed class ImportInputs
{
    [Input(Help = "Shown in the result of the run.")]
    public string Name { get; init; } = "";          // required: the author chose no value

    [InputRange(1, 5000)]
    public int MaxRows { get; init; } = 500;         // optional, 500 when left out

    [InputChoices("skip", "stop")]
    public string? OnError { get; init; }            // optional, no default

    [Input(PlatformSupplied = true)]
    public int? RetryRowNumber { get; init; }        // set by a retry, never by an operator
}
```

Declare it with `InputSpecification.For<ImportInputs>()` on the `ModuleProcedureDeclaration` (or on the `OperationDefinition`), and read it in a step:

```csharp
var inputs = parameters.ReadInputs<ImportInputs>();
```

| Property | Becomes |
|----------|---------|
| `string` | Short text. `[Input(LongText = true)]` for several lines, `[InputChoices(...)]` for a list |
| `long`, `int`, `short`, `byte` | Whole number. A smaller type also sets its own limits, and a wider `[InputRange]` is a fault |
| `decimal` | Exact decimal. `double` and `float` are refused, because they round |
| `bool` | Yes or no |
| `DateOnly`, `TimeOnly`, `DateTimeOffset`, `TimeSpan` | Date (`2026-01-31`), time (`14:30`), date and time with its offset, duration (`01:30:00`) |
| `Uri` | Web address: a full `http` or `https` address, without a user name or password |
| `TimeZoneInfo` | Time zone name, such as `Europe/London` |
| `MailAddress` | One email address, without a display name |
| `decimal` with `[InputMoney("USD")]` | An amount in that currency, with at most 2 decimals. `Decimals = 0` changes that |
| a list, such as `IReadOnlyList<string>` | A list of values. Not for long text, `bool` or secrets |
| a list of an `enum`, or of `string` with `[InputChoices(...)]` | Several choices |
| a list of a class of your own | Rows. Each property of the class is a column |
| `SecretInput` | Secret. Only for settings, and it cannot have a default |
| an `enum` | A choice of its members |

- **Required or not.** An input is required when it is marked `required`, or when it cannot be null and still has its starting value (`0` or `""`). A nullable property, a `bool`, `[Input(Optional = true)]`, or a starting value of your own makes it optional. Your own starting value is the default.
- **Names.** The request uses the property name in camelCase. `[Input(Name = "...")]` changes it.
- **Limits.** `[InputRange]` for numbers, money, dates and times (give decimals and dates as text), `[InputLength]` for text. On a list they apply to each value. `[InputItems(20)]` limits how many values or rows there may be, and without it there may be 1000.
- **Several values.** Use an array, `List<T>` or an interface such as `IReadOnlyList<T>`. Blank values and empty rows are left out, a cell left empty takes the default of its column, and a list without values counts as not given. A `Min` on `[InputItems]` therefore counts only once something is entered. A column can have any type except a secret or another list.
- **Class shape.** A public constructor without arguments, and public getters and setters (`init` is fine). A class without any attribute works too.

What Apperture does with it:

1. **At startup** both hosts refuse a faulty description and name the module, procedure and input.
2. **At launch** values are read as their declared type. A wrong type, a missing required value, a value outside its limits and an unknown name are all reported together, and no run is created.
3. **In the worker** the step receives the typed values. Values are never rounded.
4. **On retry** the saved values are checked again. When they no longer fit, the retry is refused and names the inputs.

**An input that follows a setting.** When an operator can save a usual value for the integration, link the input to that setting:

```csharp
[InputRange(1, 5000)]
[FromSetting(typeof(ImportSettings), nameof(ImportSettings.MaxRows))]
public int MaxRows { get; init; } = 500;
```

A run then uses the value it was given, else the saved setting, else the default. This is the same for a person, an API caller and a schedule. The run page shows which of them each value came from. A retry keeps the original values, even when the setting has changed since. A saved setting that cannot be used refuses the start and names the setting, unless a value is given for that run.

The link is checked when both hosts start. The setting must be one of the same module's own, have the same type, and not be a secret. The input must accept everything the setting accepts, and may not state another default. An input without a default takes the setting's. Read a linked value from the inputs in the step, not from the settings: only the inputs hold what was entered for this run.

Clearing the field in a form returns it to the setting or the default, also for an input that has only a default. An operator therefore cannot replace either with an empty text. If that matters, offer a choice for it.

Rows and money in one class:

```csharp
[InputSpec("My.Module.refund")]
public sealed class RefundInputs
{
    [InputItems(50)]
    public required IReadOnlyList<RefundLine> Lines { get; init; }

    public MailAddress? CopyTo { get; init; }
}

public sealed class RefundLine
{
    public required string Account { get; init; }

    [InputMoney("USD")]
    [InputRange(Min = "0.01")]
    public required decimal Amount { get; init; }
}
```

A step that runs for several procedures should read a smaller class that holds only the inputs they all declare. The module test host fails a test whose step looks up a name that nothing declares.

`WorkflowDefinition` has no inputs of its own. A workflow started without a procedure, or by a procedure that declares `null`, gets its values unchecked, with their natural JSON types. Only the names that Apperture sets itself for one of that workflow's procedures are refused. A procedure that declares `null` and starts an operation uses the operation's own inputs. A start that names a procedure which does not start that workflow or operation is refused. A retry whose saved procedure no longer exists, or starts something else, is repeated unchecked. A schedule keeps the values entered for it and is checked like any other start. When its values no longer fit, for example because a new version of the module requires another input, it starts no run and says which input to correct.

### The input file

A class is enough for a short form. When a form needs parts with titles, other wording or stricter limits, add a file whose name ends in `.inputs.json` beside the class and embed it:

```xml
<EmbeddedResource Include="*.inputs.json" />
```

```json
{
  "$schema": "https://raw.githubusercontent.com/Intechral-Solutions/Apperture-Core/master/schemas/apperture-input-file.schema.json",
  "id": "My.Module.import",
  "groups": [
    { "title": "What to import", "fields": ["name"] },
    { "title": "When a row fails", "help": "Failed rows can be retried later.", "fields": ["onError", "maxRows"] }
  ],
  "fields": {
    "maxRows": { "label": "Most rows", "max": 1000 },
    "onError": { "choices": [{ "value": "skip", "label": "Skip the row" }, { "value": "stop", "label": "Stop the import" }] }
  }
}
```

The `id` is the one in `[InputSpec]`, and it connects the file to the class. The file works for launch inputs and for settings. With the `$schema` line an editor suggests the properties and marks mistakes. [`import.inputs.json`](../../src/Apperture.Modules/Sample.FileImport/Sample.FileImport.Module/import.inputs.json) is a working example.

| In the file | Effect |
|---|---|
| `groups` | Parts of the form in this order, each with its inputs in this order. An input that no group names comes last, under "Other", so no group can have that title. Each title is used once |
| `label`, `help` | Replace those of the class |
| `required: true` | An optional input without a default must be filled in |
| `min`, `max`, `minLength`, `maxLength`, `minItems`, `maxItems` | A stricter limit |
| `choices` | Fewer choices, another order, or labels |
| `columns` | The same for each column of a table |

- **Only stricter.** A looser limit, `required: false` or a new choice is refused. The name, type, default, currency and linked setting belong to the class. The default must still fit a limit that the file makes stricter.
- **At startup** both hosts refuse a file that cannot be read, that names an input or property that does not exist, or whose `id` no class in the assembly has. They also refuse a file for a class that no procedure, operation or settings use, such as the class of a table's rows: its columns are described under `columns` in the file of the inputs. When some modules of the assembly are not installed on that host, only the class must exist. The message names the file.
- **Linked settings.** The check that an input accepts all that its setting accepts uses both files. When the file of the inputs makes a linked input stricter, make the setting stricter too.
- **In tests** `ModuleTestHarness` reads the embedded file as the hosts do. `InputSpecification.For<T>().WithFile(json, name)` checks the text of a file by itself.

---

## 4. Execution model

**SDK boundary (SDK-6A):** Reference `Apperture.ModuleSdk.Integration` for step handlers, operation itemization, retry handlers, and settings and connections. Do **not** reference `Apperture.Core.Application`, persistence, or Management API from module projects. Platform runtime adapters translate SDK writes into durable stores.

Orchestration is **workflow-centric**: the runtime invokes registered step handlers in definition order. Modules do not enqueue arbitrary steps or bypass the executor.

### Step handler contract

```csharp
public interface IStepHandler
{
    ValueTask<object?> ExecuteAsync(
        IStepExecutionContext context,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default);
}
```

`IStepExecutionContext` provides:

- `Signals` — events, logs, telemetry, correlation ([section 6](#6-platform-signals))
- `PlatformEvents` — compatibility alias for `Signals.Events`
- `ReadSettingsAsync<T>()` — the integration's saved settings ([section 5](#5-settings-connections-bindings-and-slots))
- `ResolveSlotAsync<T>(slotName)` — slot-bound dependencies ([section 5](#5-settings-connections-bindings-and-slots))
- Correlation fields: `ModuleId`, `IntegrationId`, `RunId`, `ProcedureId`, `ScheduleId`, `CorrelationId`, `CausationId`

Pass `CancellationToken` through to I/O; there is no separate module cancellation API.

### Interrupted steps

A step is interrupted when its worker stops, crashes or loses the database for longer than its claim lasts. Finished steps are not repeated. What happens to the interrupted one depends on what your module says about it:

| | After an interruption |
|---|---|
| The module says nothing | The run is **held**. An operator looks at what the step did, and then lets it run again, confirms that it is done, or cancels the run |
| The step is safe to repeat | It starts again from its beginning, possibly on another worker. After three repeats, the next interruption holds the run too |

```csharp
new WorkflowDefinition(DefinitionId, "Nightly import", ModuleId, ["Load", "Save", "Report"])
{
    StepsSafeToRepeat = ["Load", "Report"],
    StepRepeatLimits = new Dictionary<string, int> { ["Load"] = 5 }   // only when three does not fit
};

new OperationDefinition(id, "Refresh", ModuleId, OperationCategory.Command, null, []) { SafeToRepeat = true };
```

- **Say that a step is safe to repeat only when it is.** A second run must do no harm, also when the first one did all of its work or only half. Steps that only read are safe. A step that posts or sends something is safe when it checks what is already done, or gives the other system a key it can recognise, such as the run id with the step name. Apperture does not promise that an effect in another system happens only once.
- **The number of repeats** is three unless you set another, from 1 to 10. For an operation it is `RepeatLimit`. It counts interruptions since an operator last decided. A step that fails is never repeated by itself.
- **The worker does not start** when a rule names a step that the workflow does not have, or gives a number to a step that is not marked as safe.
- **`context.Attempt`** is 1 the first time and counts up. Use it in messages, not to decide what is already done.
- **When a step cannot tell whether its work was done,** for example because a call that posts something timed out, throw `StepOutcomeUnknownException`. The run is held at once, also for a step that is safe to repeat. The message is shown to the operator, so say what to check, and put no secrets in it.

  ```csharp
  catch (TimeoutException ex)
  {
      throw new StepOutcomeUnknownException($"The bank did not confirm batch {batch.Number}. Look for it in the bank's portal.", ex);
  }
  ```

  Do not rely on it to keep an unsafe step from running twice. When the database cannot be reached or the worker lost the run, the report is not saved, and a step marked as safe runs again. After a time limit the run fails and after a cancel it is cancelled, also when the step throws this.

- **After an operator confirms a step as done,** the next step runs. The confirmed one never returned, so nothing it would have [saved for later steps](#data-for-later-steps) is there.

What to watch for in the step itself:

- **When the token is cancelled, stop and throw.** It means that the worker is stopping, that another worker has taken the run or soon could, that the step reached its [time limit](#time-limits), or that an operator cancelled the run. Call `cancellationToken.ThrowIfCancellationRequested()`, or let the exception of a cancelled call through. After a stop or a lost claim the step is recorded as interrupted. After a time limit the run fails, and after a cancel it is cancelled. That is also so when the handler turns the cancellation into a declared failure.
- **Return only when the work is done.** A normal return is always recorded as completed, also after the token was cancelled. A loop such as `while (!cancellationToken.IsCancellationRequested)` that then returns would record unfinished work as completed.
- **Stop promptly.** A step has 30 seconds. After that the worker goes on without it and the run says that the step may still be working. Never block a thread without looking at the token.
- **Once another worker has taken the run,** nothing the step still does is recorded, and saving an operation item throws.
- **Keep nothing in memory between steps.** The next step may run on another worker. Save what it needs with [`SaveStepData`](#data-for-later-steps). Each step also gets its own services and database context.
- **When a step fails**, its warning and error events are saved. Its other events are not, because they could announce work that did not succeed.

### Data for later steps

What a workflow step returns is for people: a short summary of it is kept with each completed step and shown on the run's page, so return no secrets. What the next steps need is saved separately.

A step of a workflow can leave a small object for the steps after it:

```csharp
context.SaveStepData(new LoadedBatch(batchId, rows.Count));                             // in step "Load"

var loaded = await context.ReadStepDataAsync<LoadedBatch>("Load", cancellationToken);   // in a later step
```

- It is kept only when the step completes. Saving again replaces what the step saved before.
- One step can save 64 KB of JSON. Save where the data is, such as a file name or a batch id, not the data itself.
- Save no passwords or other secrets. The object is stored in Apperture's database as it is.
- Use plain values in it. A `MailAddress` or `TimeZoneInfo` cannot be read back, so save the address or the name of the zone as text, and not the whole class of your inputs.
- Reading what is not there throws `StepDataMissingException`, which fails the run with a message that names the step.
- An operation has one step, so nothing can read what it saves.
- In tests, `IntegrationProcedureTestHost` passes the data from step to step. For a single handler, give `HarnessStepExecutionContext` the data with `WithStepData`, and look at what it saved with `GetSavedStepData`.

### Time limits

A step may run for 30 minutes unless the module says otherwise. Set another limit on the definition when a step normally needs more, or should fail sooner:

```csharp
new WorkflowDefinition(DefinitionId, "Nightly import", ModuleId, ["Load", "Save"])
{
    StepTimeLimits = new Dictionary<string, TimeSpan> { ["Load"] = TimeSpan.FromHours(2) }
};

new OperationDefinition(id, "Refresh", ModuleId, OperationCategory.Command, null, []) { TimeLimit = TimeSpan.FromMinutes(5) };
```

- Choose what the slowest normal run needs, with room to spare. The limit is for a step that is stuck.
- An operator can change the limit for one integration, on its settings page under **Advanced settings**. Apperture makes that setting for every step and operation, so declare none yourself.
- A saved change belongs to the workflow's id and the step's name. After you rename either, your own limit applies again.
- The worker's own maximum, 24 hours by default, caps every limit.
- A limit must be between 1 second and 7 days. Neither host starts when a step or an operation has another one.
- The worker does not start when a limit names a step that the workflow does not have.

### Operator-visible outcomes (`OperatorExecutionResult`)

Use one explicit model for run detail semantics (ADR-0022/0023). Preferred patterns:

| Goal | Preferred authoring |
|------|---------------------|
| Inline success payload | `return OperatorExecutionResult.SuccessInline(payload);` |
| Summary-only success | `return OperatorExecutionResult.SuccessSummaryOnly(payload);` |
| Withhold success payload | `return OperatorExecutionResult.SuccessWithheld();` |
| Fail with summary only | `throw OperatorExecutionResult.FailSummaryOnly(summary);` |
| Fail with inline-safe diagnostics | `throw OperatorExecutionResult.FailInline(summary, diagnostics);` |
| Fail, withhold diagnostics | `throw OperatorExecutionResult.FailWithheld(summary);` |

**Supported fallbacks:** `OperatorRunOutput`, plain `object?` returns, ordinary exceptions (captured by default failure behavior). **Discouraged** for new handlers when declared intent is feasible.

Copyable snippets: [execution-contract-handler-patterns.md](./execution-contract-handler-patterns.md).

### Workflow failure vs platform events

| Mechanism | Use when |
|-----------|----------|
| `OperatorExecutionResult.Fail*` / exceptions | Step/workflow should fail; operator sees run failure |
| `Signals.Events` | A **durable fact** should exist for timelines/notifications (declared in manifest) |

Do not rely on `ILogger.LogError` or operational logs to represent notification-worthy failures.

### Handler registration (current)

The worker host calls `IModuleStepHandlerRegistrar` for each DI-registered module:

```csharp
public void RegisterStepHandlers(IStepHandlerRegistry registry)
{
    registry.Register(ModuleId, "Validate", new HelloWorldValidateStepHandler());
    registry.Register(ModuleId, "DoWork", new HelloWorldDoWorkStepHandler());
    registry.Register(ModuleId, "Complete", new HelloWorldCompleteStepHandler());
}
```

Handlers are typically constructed with `new`. You may pass dependencies via handler constructors if **your module** constructs the instance (e.g. Proof passes `ILogger` into `SyncRecentStudentsStepHandler`). The host does not resolve handlers from DI today.

> **Planned:** DI-backed handler factory (Epic 103A — document only; handlers must still use context-only signals).

Startup checks: `WorkerHostStartupValidation` validates the module list and signal manifests, and that every workflow step and every operation of every registered module (enabled or not) has a handler. If one is missing, the worker does not start and the error names each module, definition and step. If a step without a handler is reached at run time anyway, the run is recorded as failed, with an error text that names the step and the module. The code `step_handler_missing` appears only in the run-failed platform event, which is sent only when lifecycle platform events are turned on (they are off by default); it is not stored on the run. A handler that ran and returned `null` still completes.

### Operations (MVP contract)

Implement `IOperationDefinitionProvider` and yield `OperationDefinition` records:

1. **`OperationDefinition.Id`** — stable external identity (API routes, persisted references).
2. **`OperationDefinition.Name`** — single handler step name (must match a registered handler).
3. **`Inputs`** — optional [launch inputs](#launch-inputs-operations-and-procedures), used when the operation is started without a procedure that declares its own.

Operation execution is **one step only**; use workflows for multi-step durable work.

### Procedures

`ModuleProcedureDeclaration` ties an integration-scoped operator action to a workflow or operation:

| Field | Role |
|-------|------|
| `Id` | Stable procedure id |
| `LaunchKind` | `Workflow` or `Operation` |
| `TargetDefinitionId` | Workflow or operation definition id |
| `Inputs` | What the operator is asked for; see [launch inputs](#launch-inputs-operations-and-procedures) |

Operators launch procedures from Integration Detail or [Execute](../01-architecture/control-panel-ui.md) (`/execute`); the platform validates integration readiness and permissions before dispatch.

---

## 5. Settings, connections, bindings, and slots

### Describe settings and connections

What is saved for each integration, and the systems it connects to, are described like launch inputs: once, as classes.

```csharp
public sealed class ImportSettings
{
    [Input(Name = "acme.import.folder", Help = "Where new files arrive.")]
    public string Folder { get; init; } = "";           // required: the author chose no value

    [Input(Name = "acme.import.maxRows")]
    [InputRange(1, 5000)]
    public int MaxRows { get; init; } = 500;             // 500 until an operator saves another value

    [Input(Name = "acme.import.token")]
    public SecretInput? Token { get; init; }             // stored apart, never shown
}

public sealed class ImportConnections
{
    [Connection(Label = "Database", Help = "Where the rows go.", Kind = ConnectionCapabilityKinds.RelationalDb)]
    public required IDbConnection Db { get; init; }      // the slot is named "Db"

    public ISftpFileClient? Archive { get; init; }       // nullable: optional
}
```

The module implements `IIntegrationConfigurationContributor`:

```csharp
public IntegrationConfiguration GetIntegrationConfiguration() => IntegrationConfiguration.Empty
    .WithSettings<ImportSettings>()
    .WithConnections<ImportConnections>()
    .ForProcedure("Acme.Import.procedures.run", needs => needs
        .Setting<ImportSettings>(s => s.Folder)
        .Connection<ImportConnections>(c => c.Db));
```

- **Settings** use the attributes and types of [launch inputs](#launch-inputs-operations-and-procedures). The setting name is the key its value is stored under, so give it a name that starts with your module's, and do not change it later. To turn a secret into an ordinary setting, or the reverse, use a new name: the saved secret or value stays under the old one. Two modules cannot use the same name.
- **Connections** take their slot name from the property, or from `[Connection(Name = "...")]`. The property type is what the step resolves. This is the only declaration of a slot: nothing has to be registered at startup.
- **Needs.** A procedure listed with `ForProcedure` cannot start without the settings and connections named there, and needs no others. A procedure that is not listed needs everything that is required.
- **At startup** both hosts refuse a faulty description and name the module and the setting, connection or procedure.

Read the settings in a step:

```csharp
var settings = await context.ReadSettingsAsync<ImportSettings>(cancellationToken);
var token = settings.Token is null ? null : await settings.Token.ReadAsync(cancellationToken);
```

The step receives checked values, with the defaults for what is not saved. A saved value that is no longer allowed, or a required one that is missing, fails the step and names the setting. The default never stands in for it. This covers every setting in the class the step asks for, so let a step read a smaller class with only the settings it uses. In that class, a setting that the module declares as optional and without a default must be nullable too. A run without an integration receives the defaults. A service can take `IIntegrationSettingsAccessor` instead, which works while a step runs. To let a launch use a saved setting as its default, [link the input to it](#launch-inputs-operations-and-procedures).

In tests, use `WithSetting(name, value)` on `ModuleTestHarness` and `IntegrationProcedureTestHost`. The procedure test host also fills linked inputs from it.

### Slots

Modules never receive connection ids. Access external systems only through **declared slots** resolved at runtime.

### Resolution flow

1. Operator binds an **active connection** to a **slot** for `(moduleId, slotName)` on an integration.
2. At step execution, `context.ResolveSlotAsync<T>(slotName)` looks up the binding and returns a live client (e.g. `IDbConnection`, `ICampusNexusApiClient`).
3. No binding or inactive connection → `null` (handler decides policy).

Resolution is **integration-scoped** when the run carries an integration id. See [runtime-connection-resolution.md](../01-architecture/runtime-connection-resolution.md).

### Safe patterns

**Optional dependency (return early):**

```csharp
var conn = await context.ResolveSlotAsync<IDbConnection>("Db", cancellationToken);
if (conn is null)
    return null;
using (conn) { /* ... */ }
```

**Required dependency (throw if missing):**

```csharp
await context.ExecuteWithSlotAsync<IDbConnection>("Db", async (db, ct) =>
{
    // use db
    return OperatorExecutionResult.SuccessSummaryOnly(new { message = "Done." });
}, cancellationToken);
// Throws SlotNotBoundException when null
```

### Examples in repo

| Module | Slots | Client types |
|--------|-------|--------------|
| HelloWorld | `Db` | `IDbConnection` |
| Proof.CampusNexus.StudentReview | `CnsApi`, `IntegrationDb` | `ICampusNexusApiClient`, `IDbConnection` |

Bindings are configured per integration in Management UI.

**Do not** call APIs that accept raw `ConnectionId` from module code.

---

## 6. Platform signals

Canonical conventions: [ADR-0038](../02-decisions/ADR-0038-platform-signals-sdk-conventions.md). Catalog and emitter status: [platform-signal-catalog.md](../01-architecture/platform-signal-catalog.md).

Step handlers use **`context.Signals` only**. Do not resolve `IModulePlatformEventEmitter`, `IModuleOperationalLogger`, or `IModuleTelemetry` from DI inside handlers.

### Surfaces on `context.Signals`

| Member | Purpose | v1 behavior |
|--------|---------|-------------|
| **`Events`** | Durable facts in `PlatformEvents` | Fail-fast when platform events are enabled and validation fails. Saved together with the step's result, so a query during the step does not find them |
| **`Logs`** | Correlated operator diagnostics | Best-effort via structured `ILogger`; **not** notification triggers |
| **`Telemetry`** | Optional metrics | No-op in default hosts unless host wires an adapter |
| **`Correlation`** | Emit context (`IntegrationId`, `RunId`, …) | Same fields as context; pass as first argument to `EmitAsync` |

```csharp
await context.Signals.Events.EmitAsync(
    context.Signals.Correlation,
    "demo.completed",
    new Dictionary<string, object?> { ["message"] = "Done." },
    cancellationToken: cancellationToken);

context.Signals.Logs.LogOperational(
    OperationalLogLevel.Information,
    "myModule.step.completed",
    "Step finished.",
    new Dictionary<string, object?> { ["rows"] = count });

context.Signals.Telemetry.RecordCounter("myModule.rows.processed", count);
```

### `context.PlatformEvents` (compatibility)

Aliases **`context.Signals.Events`**. Prefer **`Signals.Events`** in new code. Existing tests may assert either path (`HelloWorldSignalsAdoptionTests`).

### Manifest: declare before emit

Every signal name used in code must appear on **`ModuleManifest.Signals`**. Undeclared emits throw at validation time. Emit with the **short name** only; the platform sets full `type`, `source`, `severity`, `subject`, and correlation extensions.

### When to use which surface

| Need | Use |
|------|-----|
| Fact operators or notifications should react to | `Signals.Events` |
| Troubleshooting detail for a run/integration/step | `Signals.Logs` |
| Optional measurement (loss acceptable) | `Signals.Telemetry` |

### Emit semantics (module-authored)

| Condition | Behavior |
|-----------|----------|
| `PlatformEvents:Enabled=false` | Skip emit; skipped result; step continues |
| Emitter not registered | Skip; step continues |
| Enabled + validation or SQL failure | **Fail-fast** — step fails |

Payload rules: camelCase keys; required properties per manifest; max serialized size ~16 KB; no secrets, tokens, or raw PII blobs. See ADR-0038 §6.

### Platform-owned lifecycle events

The platform emits `apperture.execution.run.completed`, `apperture.execution.run.failed` and `apperture.execution.run.held` via `ExecutionLifecyclePlatformEventEmitter` **after** the run's state is committed. Emission is **best-effort** (does not change run status).

| Setting | Default | Notes |
|---------|---------|-------|
| `PlatformEvents:Enabled` | (host config) | Master switch |
| `PlatformEvents:ExecutionLifecycle:Enabled` | **false** | Lifecycle types off unless enabled |

**Modules must not emit** `apperture.execution.run.*` or other platform lifecycle types.

### Notifications (v1)

**Only durable platform events** drive notification rule evaluation in the current release. Log-source rules, telemetry aggregate rules, and calendar-specific signal APIs are **not available**.

> **Future:** Built-in notification definitions shipped in module manifest (ADR-0037 §7) — not implemented in `Apperture.Modules` today. See [section 8](#8-notifications-integration).

---

## 7. Testing modules

Package: **`Apperture.ModuleSdk.Testing`** (no SQL; fake signal recorders).

### Quickstart

```csharp
var harness = ModuleTestHarness.ForModule(new HelloWorldModule())
    .WithIntegrationId("int-1")
    .WithRunId("run-1")
    .WithSlotResolver(slot =>
        string.Equals(slot, "Db", StringComparison.Ordinal) ? new HarnessStubDbConnection() : null)
    .Build();

var result = await harness.ExecuteStepAsync(
    new HelloWorldCompleteStepHandler(),
    "Complete",
    new Dictionary<string, object?> { ["emitDemoPlatformEvent"] = true });

harness.PlatformEvents.ShouldContain("demo.completed");
var ev = harness.PlatformEvents.GetEvent("demo.completed");
ev.EventType.Should().Be("apperture.module.sample.helloworld.demo.completed");

var context = harness.CreateStepContext("Complete");
await new HelloWorldCompleteStepHandler().ExecuteAsync(context, parameters);
var logs = ModuleTestHarness.GetOperationalLogs(context);
logs.OperationalLogs.Should().Contain(l => l.Code == "helloworld.complete.started");
harness.Telemetry.Counters.Should().Contain(c => c.Name == "helloworld.complete");
```

### Builder options

`WithIntegrationId`, `WithRunId`, `WithProcedureId`, `WithScheduleId`, `WithCorrelationId`, `WithCausationId`, `WithPlatformEventsEnabled(bool)`, `WithSlotResolver(Func<string, object?>)`, `WithSetting(name, value)`.

### Assertions

| API | Asserts |
|-----|---------|
| `harness.PlatformEvents.ShouldContain("signalName")` | Declared signal was emitted |
| `harness.PlatformEvents.GetEvent("signalName")` | Type, correlation, `DataJson` |
| `ModuleTestHarness.GetOperationalLogs(context)` | Operational log codes and levels |
| `harness.Telemetry.Counters` / durations | Recorded metrics |
| `harness.AssertManifestValid()` | Manifest signal validation |

### Other tests

- **Undeclared emit** → `PlatformEventValidationException` (`ModuleTestHarnessTests`)
- **Handler return values** — standard unit tests on `OperatorExecutionResult` / thrown failures
- **Reference tests:** `ModuleTestHarnessTests`, `HelloWorldSignalsAdoptionTests`

---

## 8. Notifications integration

### How module events enter the catalog

At Management startup, known modules contribute declared signals to **`CompositePlatformEventCatalog`**. The merged catalog powers:

- Notification definition authoring (valid `event.type` values)
- Template variable allowlists per type ([platform-signal-catalog.md](../01-architecture/platform-signal-catalog.md))

Example full type for HelloWorld `demo.completed`:

`apperture.module.sample.helloworld.demo.completed`

### What operators do

1. Ensure the worker emits events (`PlatformEvents:Enabled=true` and module signal declared).
2. Create or edit a **notification definition** scoped to an integration (user-created) or use platform built-ins where seeded.
3. Set rule `eventTypes` to the **full** type string from the catalog.
4. Use only **allowlisted** template variables for that type in templates.

### Safe payload design for notifications

- Include stable business fields (`failureCode`, `recordsProcessed`, opaque ids).
- Use short excerpts for human-readable text (`failureMessageExcerpt` pattern in catalog types).
- Do not put secrets, connection strings, or full stack traces in `data`.
- Declare `RequiredDataProperties` so validation fails fast at emit time.

### Built-in module notification definitions

Sample.HelloWorld ships a built-in notification definition (`module.sample.helloworld.demo.completed`) seeded by migration Epic 121. It fires when the Complete step emits `demo.completed` (default on; disable per-run with `emitDemoPlatformEvent=false`).

Operators enable email delivery via **My notifications** (S9) for “HelloWorld demo completed”. Management Host polls worker-emitted module platform events for notification evaluation (S13A).

See [S13A HelloWorld notification debugging](../02-decisions/S13A-helloworld-notification-pipeline-debugging.md).

### Out of scope for module authors

- Log-source or telemetry-based notification rules
- Calendar- or schedule-specific module signal SDK
- Digest scheduler, non-email channels — platform notification backlog (operator email preferences: `/me/notifications`, S9)

See [epic77-notification-system-backlog.md](../03-operations/epic77-notification-system-backlog.md).

---

## 9. Operational and security guidance

| Topic | Guidance |
|-------|----------|
| **Secrets** | Use `SecretRef` on connections; never in workflow parameters, event payloads, or log `data` |
| **PII** | Prefer opaque ids; redact excerpts in notification-bound fields |
| **Audit** | Governance actions only (`IAuditService`); not operational step diagnostics |
| **Logs** | Correlated diagnostics; not durable compliance storage in v1 |
| **Events** | Durable facts; fail-fast when enabled and emit is intentional |
| **Lifecycle observer** | Platform run events are best-effort; module emits remain fail-fast when enabled |
| **Idempotency** | Pass idempotency keys on workflow/operation/procedure starts; platform may set `dedupekey` / `subject` on events |
| **Errors in payloads** | Stable `failureCode` + short excerpt; not full exception strings |

---

## 10. Packaging, registration, and deployment

### On-prem worker (shipped)

1. Add module project reference to the worker host.
2. Register module in DI, e.g. `builder.Services.AddSingleton<HelloWorldModule>();`
3. Expose all modules: `builder.Services.AddSingleton<IEnumerable<IModule>>(sp => new IModule[] { ... });`
4. Call `AddRuntimePlatformEvents(configuration)` before hosted services.
5. `IStepHandlerRegistry` is populated from `IModuleStepHandlerRegistrar` implementations.

See `Apperture.RuntimeHost.Windows.WorkerHost/Program.cs` for the explicit known-module list pattern.

### Management host

Modules are discovered for lifecycle, menus, procedure registry, and catalog merge via `IModuleRegistryService` (installed/enabled state). Module admin UI lives under Config → **Modules** (`/modules`).

### Cloud

Same module code patterns; deploy **one module per Function App** per product guidance.

### Future (not shipped)

- NuGet/module package install without recompiling worker
- Dynamic module load
- Module `.Ui` Razor composition in Management shell
- Manifest JSON file format for non-code tooling (spec TBD)

---

## 11. Common recipes

### Emit a declared platform event

```csharp
await context.Signals.Events.EmitAsync(
    context.Signals.Correlation,
    "demo.completed",
    new Dictionary<string, object?> { ["message"] = "Processing finished." },
    cancellationToken: cancellationToken);
```

### Log a diagnostic

```csharp
context.Signals.Logs.LogOperational(
    OperationalLogLevel.Information,
    "proof.studentReview.sync.completed",
    "Sync completed.",
    new Dictionary<string, object?> { ["retrieved"] = rowCount });
```

### Resolve a slot

```csharp
var api = await context.ResolveSlotAsync<ICampusNexusApiClient>("CnsApi", cancellationToken);
if (api is null)
    throw OperatorExecutionResult.FailInline("CNS slot not bound.", new { code = "missingCnsSlot" });
using (api) { /* ... */ }
```

### Return success or failure

```csharp
return OperatorExecutionResult.SuccessSummaryOnly(new { message = "Done.", step = "Complete" });

throw OperatorExecutionResult.FailInline("Validation failed.", new { reason = "missing_field" });
```

### Test a handler with ModuleTestHarness

```csharp
var harness = ModuleTestHarness.ForModule(new MyModule())
    .WithRunId("run-1")
    .WithSlotResolver(name => /* stubs */)
    .Build();

await harness.ExecuteStepAsync(new MyHandler(), "MyStep", parameters);
harness.PlatformEvents.ShouldContain("my.event");
```

---

## 12. Anti-patterns

- Using `ILogger.LogError` or operational logs as a substitute for notification-worthy **platform events**
- Resolving `IModulePlatformEventEmitter` / `IModuleOperationalLogger` / `IModuleTelemetry` from `IServiceProvider` in step handlers
- Emitting signal names **not declared** in `ModuleManifest.Signals`
- Emitting **`apperture.execution.run.*`** or other platform lifecycle types from module code
- Putting secrets, connection strings, or tokens in event or log `data`
- Calling `IAuditService` for operational workflow failures
- Relying on **telemetry** for alerts in v1
- Treating operational logs as durable audit or compliance records
- Passing **connection ids** into handlers or bypassing slot resolution
- Designing around message handlers or a bus instead of workflow steps

---

## 13. Future extension points

The following are **planned or backlog** — not available for module authors today:

| Area | Notes |
|------|-------|
| Calendar / schedule module signal SDK | Not shipped |
| OpenTelemetry `IModuleTelemetry` adapter | Epic 103A Signals-07 |
| Log elevation to `apperture.module.*.log.*` events | Epic 103A Signals-08 |
| DI handler factory / activator | Epic 103A |
| `TryEmitAsync` / per-signal best-effort emit policy | ADR amendment if needed |
| Manifest configuration schema + UI | Future |
| Module Razor UI in Management | Placeholder projects only |
| Built-in notification definitions in manifest | ADR-0037; no module seeds yet |
| Log-source / telemetry notification rules | Epic 77 backlog |
| Notification digest, journal UI, user preferences | Platform features, not module SDK |

For implementation tracking, see [Epic 103A plan](../02-decisions/Epic103A-Platform-Signals-SDK-Stabilization-Implementation-Plan.md).
