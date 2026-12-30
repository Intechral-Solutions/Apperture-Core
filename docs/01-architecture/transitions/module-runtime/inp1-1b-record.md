# INP-1.1b: typed settings and connections

| | |
|---|---|
| Status | `merged`: checks on the merge commit are recorded in section 8 |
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
- **Management API:** in the list of what a module declares, a setting no longer has `group`, a connection no longer has `allowMultipleBindings`, and `valueKind` now holds the name of the input type, such as `text` instead of `String`.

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

## 5. Local runs

These are `local` runs of the development runner, which its rules do not count as evidence.

| Suite | Commit | Result |
|---|---|---|
| Unit | `9071acfb` | 6,785 passed, 4 skipped |
| Architecture | `60fff8d8` | 39 passed |
| Management UI components | `60fff8d8` | 561 passed |
| Management UI shared code | `60fff8d8` | 1,665 passed |
| SQL and HTTP: module settings, integration configuration, governance | `9071acfb` | 76 passed |
| SQL and HTTP: 18 more classes that touch settings, secrets, readiness, audit, schedules or launches | `60fff8d8` | 711 passed, 3 failed |
| The 3 that failed | `70918afb` | 3 passed |

The commits after `9071acfb` change tests and documents only.

**The three failures.** `WorkflowExternalControlSqlServerTests`, `RuntimeHealthBlockedDeferredSqlServerTests` and `RunsBlockedFacetSqlServerTests` relied on another test class having created the shared database. They fail in the same way on `master` (`1266bca8`) when run alone. They now create it themselves.

**No complete local run.** One was started on `904e2aee` and stopped at the two-hour limit of the machine it ran on. It had 12,243 passes and 10 failures, all in `ManagementHostGovernanceHttpTests`: the shared Hello World integration had no database, which Greet now needs. The fixture now gives it one. The hosted checks are the complete run. The browser suite was not run locally.

## 6. Independent review

| Round | Reviewer | Commit | Verdict |
|---|---|---|---|
| 1 | Separate agent, by reading | `904e2aee` | Accept with bounded obligations: F-01 to F-08 |
| 2 | Same reviewer, by reading | `28339960` | Accept with bounded obligations: F-09, F-10 and a missing test |
| 3 | Same reviewer, own clone, builds and broken versions | `9071acfb` | Accept |

| ID | Finding | Handling |
|---|---|---|
| F-01 Medium | A step that reads a smaller class could get 0, or a default nobody declared, for a setting that is not set | The class is refused by name |
| F-02 Low | A saved row that was never a secret made all settings of the integration unreadable | Only that setting has a problem. Its text is not repeated |
| F-03 Low | An unusable yes/no value was shown as "Off", and an unusable number probably as blank | Shown as saved, in a list or a text box |
| F-04 Low | Changing a setting from secret to ordinary, or back, under the same name shows the reference and keeps the old secret | The guide asks for a new name |
| F-05 Low | A clash with one of Apperture's own names was missed when only the case differed | Found on first use. See section 7 |
| F-06 Informational | A problem that readiness calls advisory can still fail a step that reads the settings | Documented |
| F-07 Informational | The Management API's list of declarations changed shape | Named in section 2 |
| F-08 Informational | This record miscounted the rules | Corrected |
| F-09 Low | Readiness said nothing about such a row for an optional secret | Reported, and blocks a procedure that needs the secret |
| F-10 Informational | This record left out two effects of blocking Greet | Added to section 2 |

In round 3 the reviewer ran 425 tests in the affected classes, all passing, one of them its own. That one, which sets an unusable yes/no value to "Off", is now part of this change. The reviewer then made seven mistakes on purpose. Tests caught six, and leaving out the worker's settings argument did not compile.

Reports, logs and the reviewer's test are archived with the steward's private project records, in `evidence/2026-12-29-inp1.1b`. SHA-256 of `SHA256SUMS`: `6a589b838b04b38d81b0e07183172dc3dab62cfe64f7fe66a948fee7a3425375`.

## 7. Remaining risks

- A module setting that has the same name as one of Apperture's own integration settings is found on first use, not at startup. Apperture has none today.
- Time zones are looked up on the host. Neither a Windows worker nor an image without time zone data was tested.
- A schedule for Greet on an integration without a `Db` connection stops producing runs until the connection is made. Section 2 explains why.

## 8. Pull request and closure

| | |
|---|---|
| PR | #57, head `a227f90c4b68118acac1c52fcda3b828112df878`, base `1266bca8` |
| Required checks at the PR head (run 52691874690) | `build-and-test`: success. `browser-security`: success |
| Merge commit on `master` | `f0182f39f4737070de09eeb69e7684d1dfada389` (2026-12-30) |
| Post-merge CI on the merge commit (run 52703420529) | `build-and-test`: success. `browser-security`: success |
