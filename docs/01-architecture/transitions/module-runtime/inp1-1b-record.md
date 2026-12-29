# INP-1.1b: typed settings and connections

| | |
|---|---|
| Status | `implemented`: not merged |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.10 and the [operator input conventions](../../../05-modules/operator-input-conventions.md) |
| How to use it | [Settings and connections in the module authoring guide](../../../05-modules/module-authoring-guide.md#describe-settings-and-connections) |

## 1. Scope and acceptance criteria

- **In scope:** one description of a module's settings and connections, with the rules of launch inputs; checks before saving; typed settings in a step; one module's settings for each integration; conversion of the five modules in this repository.
- **Out of scope:** saved settings as defaults of launch inputs (INP-1.2), new form controls (INP-1.3), lookups (INP-1.4), the module requirements page (SDK-8.6). No database change.

| Id | Criterion | Shown by |
|---|---|---|
| A1 | Changing Hello World's greeting changes the event of the next run | `ModuleSettingsSqlServerTests`, both isolation modes; fails on the old code (section 4) |
| A2 | A value of the wrong type, outside its limits or not among its choices is refused, and nothing is saved or audited | `ModuleSettingValueTests`, `ModuleSettingsSqlServerTests` (counts rows), `ManagementHostIntegrationConfigurationHttpTests` |
| A3 | Every type survives saving and reaches the step with the same value | `ModuleSettingValueTests` |
| A4 | A faulty or duplicate description stops both hosts and is named | `IntegrationConfigurationTests`, one row for each rule |
| A5 | An integration neither lists nor accepts another module's setting | `ModuleSettingValueTests`, `ModuleSettingsSqlServerTests`, `ManagementHostIntegrationConfigurationHttpTests` |
| A6 | Values and secrets saved before the change are still read | `ModuleSettingValueTests`, `ModuleSettingsSqlServerTests`, `SettingSecretOwnershipSqlServerTests` |
| A7 | A secret never appears in a form, message, log or audit row | `ModuleSettingValueTests`, `IntegrationSettingsAccessorSecretTests`, `SettingAuditValuePolicyTests` |
| A8 | Permissions, audit rows, secret ownership and connection resolution behave as before | Existing suites |
| A9 | One declaration of each connection, and the same slots as before | `IntegrationConfigurationTests` compares every module |
| A10 | Settings and launch inputs share one reader | `SingleInputReaderSourceGuardTests`, with self-tests |

## 2. Changes

- **Module SDK:** `IIntegrationConfigurationContributor` has one method, `GetIntegrationConfiguration()`. Settings and connections are classes, and a procedure's needs refer to their properties. New input types: web address, time zone and, for settings only, secret.
- **Steps** call `ReadSettingsAsync<T>()`. `IIntegrationSettingsAccessor` has one method, `ReadAsync<T>()`.
- **Removed:** the old declaration types, the string-keyed accessor methods, and the hosted services with which three modules registered their slots a second time. This breaks the source of any module outside this repository.
- **One resolver** of saved settings serves both hosts. There were two.

**What operators will notice**

- The settings page lists only the settings of the integration's own module and Apperture's own.
- A saved value that is no longer allowed is shown as it was saved, with the reason. One unreadable value used to stop the whole settings page from loading, and a value outside its limits passed unnoticed.
- Hello World's Greet needs its `Db` connection before it can start. It always failed without one, but it sent its `demo.completed` event first; now it does not start, so nothing is sent, and a schedule records it as blocked instead of failed. The integration as a whole shows as not ready until the connection is made. Operation ping needs none and still starts.
- Hello World's `demo.completed` message starts with the saved greeting: "Hello, Ada. HelloWorld demo completed."
- Settings that share a purpose with a launch input say that they are not used yet. INP-1.2 connects them.

## 3. Migration

None. Values stay in the same rows, under the same keys and in a form that both versions read, except that a decimal is now stored as a number. No module in this repository has a decimal setting. A value saved for another module's setting stays in the database and is no longer shown.

## 4. Regression and mutation evidence

**Old code.** The greeting test, reduced to the parts that exist there, was run on `ed335a03`. It failed: the event said "HelloWorld demo completed for Ada." and not "Good morning, Ada."

**Mutations.** Each of these mistakes was made on `88990baf` and made at least one test fail:

- each of the 15 new rules for descriptions switched off, including a name used by two modules;
- limits and choices ignored; a password allowed in a web address; an unknown time zone accepted;
- the startup check removed from the worker, the management host and the module test harness;
- another module's settings listed, read or accepted;
- an unusable saved value read as the default, in the worker and in the shared reader; not reported by readiness; not shown on the settings page;
- a missing required setting not reported; settings not handed to the step; a wrong web address in the step;
- a secret written by `ToString()`; a refused secret repeated in the message.
