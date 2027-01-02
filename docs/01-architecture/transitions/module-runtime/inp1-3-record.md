# INP-1.3: one form component and the input file

| | |
|---|---|
| Status | `in review` |
| Owner / implementer | Product owner / Claude |
| Scope source | [RC1 gate](../../rc1-program-gate.md) section 6.10 and the [operator input conventions](../../../05-modules/operator-input-conventions.md) |
| How to use it | [Launch inputs](../../../05-modules/module-authoring-guide.md#launch-inputs-operations-and-procedures) and [the input file](../../../05-modules/module-authoring-guide.md#the-input-file) in the module authoring guide |

## 1. Scope and acceptance criteria

- **In scope:** one form library for every described input, a control for each type, a question before unsaved values are lost, the input file with its published schema, and five new types: email address, money, several choices, list of values and rows.
- **Out of scope:** lookups, conditions and previews (INP-1.4), wizards and drafts (INP-1.5), custom HTML views (INP-1.6).

| Id | Criterion | Shown by |
|---|---|---|
| A1 | Every type has its own control with label, help, limits and default | `InputFormTests`, `InputFormListTests`, and all controls in a browser in `InputFormBrowserTests` |
| A2 | The form and the server accept and refuse the same values | `InputFormTests`, one table of values run against both |
| A3 | No page outside the library chooses a control for a described input | `InputFormLibraryDependencies` |
| A4 | The library calls no server and changes no page | `InputFormLibraryDependencies` |
| A5 | A form sent unchanged enters nothing. Choosing the value of the setting fixes it | `InputFormTests`, `ScheduleProcedureFieldsTests`, `ManagementHostScheduleInputsHttpTests` |
| A6 | Every type can go back to the setting | `InputFormTests`, one row for each type, `ScheduleProcedureFieldsTests` |
| A7 | Leaving with unsaved values asks first, by link, Back and closing the tab. Leaving after saving does not | `InputFormBrowserTests`, `UnsavedChangesGuardTests` |
| A8 | A secret never reaches the browser after it is saved | `InputFormTests`, `ConnectionLegacySecretFieldUiTests` |
| A9 | A form works by keyboard alone, and errors are announced | `InputFormBrowserTests` |
| A10 | Groups, order and wording of a file appear on forms and on the settings page | `InputFormListTests`, `IntegrationSettingGroupsUiTests`, `InputFileTests` |
| A11 | Each way a file can be wrong stops both hosts, and the message names the file | `InputFileTests`, one row for each rule, `IntegrationConfigurationTests` |
| A12 | A file cannot loosen a limit, drop a required mark, add a choice or change a type | `InputFileTests` |
| A13 | The published schema and the loader agree about every file whose fault the schema can know | `InputFileTests`, one table run against both |
| A14 | The new types work from the class to a completed run | `TypedLaunchInputSqlServerTests`, both isolation modes |

## 2. Changes

- **`Apperture.Management.Ui.Forms`** draws every described input: launch, schedules, connections, integration settings and platform settings. The older form components are deleted. It knows only the input descriptions, so the later authoring studio can use it.
- **The Management API** sends the description of an input itself. It used to send a few basic types and move the real format into the help text.
- **The form remembers what was changed.** It no longer guesses that from a comparison with the setting.
- **The input file** (`*.inputs.json`, embedded beside the class) adds groups and wording and may make a rule stricter, never looser. The schema is [`apperture-input-file.schema.json`](../../../../schemas/apperture-input-file.schema.json). File Import and API Polling use one.
- **Connection values** are checked against the type of their field when they are created or changed.
- **Packages:** `Microsoft.AspNetCore.Components.Web`, which Blazor already brought along, and for tests only `JsonSchema.Net` (MIT).

**What operators will notice**

- Dates and times have pickers, choices show their labels, and each problem stands at its field.
- A date and time is shown and typed on the operator's own clock.
- "Use the setting" and, on a schedule, "Keep this value" are offered where they make a difference.
- A page with unsaved values of a module asks before it is left.

## 3. Migration

`20261231200000_Inp13_SettingValueSize` lets a saved setting be longer than 512 characters, because it can now be a list or a table. It changes no saved value. Going back fails while a longer value is saved: reset those settings first. Saved settings, connections and schedule values keep their stored form. The API and the console change together and ship together. An input file is optional, and a module without one works as before.

## 4. Regression and mutation evidence

63 versions of the code were made, each with one rule deliberately broken, and the tests for that rule were run against each. A test caught every one: 56 at `2ec009dd`, the 3 about redrawing a control at `0e9aa12b`, the 2 about reading a single description at `214ccc57`, and the 2 about time limits and cleared settings at `586af07d`. They cover what counts as entered, clocks, secrets, the question before leaving, lists and rows, the input file, its schema and the faults that stop a host.

## 5. Local runs

These are checks made during the work. They are not the final evidence.

| Suite | Commit | Result |
|---|---|---|
| Unit | `586af07d` | 7,132 passed, 4 skipped |
| Management UI shared code | `586af07d` | 1,732 passed |
| Architecture | `586af07d` | 48 passed |
| SQL and HTTP, in five parts that together hold every test | `214ccc57` | 4,688 passed |
| The 847 of these that the last fix could touch | `586af07d` | Passed |
| Management UI components | `586af07d` | 882 passed |
| Host diagnostics, end to end | `040d07f1` | 7 and 1 passed |
| Browser, on a fresh clone | `586af07d` | 403 passed, 5 skipped. This one ran as a formal verification of the exact commit |

Between `214ccc57` and `586af07d` lie waits in three component test files, and the fix for the last review: time limits that no setting can hold, and a cleared setting. The commits after it change documents. These runs used lower processor and memory limits than the runner's defaults, to leave room for other work.

**A fault that only the whole suite showed.** At `d780323b` one HTTP test failed. The settings for step time limits (SDK-8.2b) have a colon in their name so that no module can take one. The new reader of a single description refused that name, and the settings page of an integration could then not be shown. `214ccc57` corrects it and has a test.

**Two tests that failed once.** At `214ccc57` a different console test failed in each of two runs, and passed in the other. One belongs to this package: it did not wait for the form to be drawn after a click. It waits since `040d07f1`, where the whole suite passed five times in a row. The other is older and ran out of its one second while the machine was busy.

## 6. Independent review

Reviewers who did not write the code read it, each time from an exact commit.

| Commit | Outcome |
|---|---|
| `8634302e` (forms) | 1 serious and 6 other findings |
| `d75fdb5a` (fixes) | Nothing serious, 7 smaller findings |
| `240ee626` (input file, lists, rows) | Nothing blocking, 6 serious and 9 minor findings. Among them: a step could not read a choice that a file had taken away since, a cleared cell did not take the default of its column, and a saved column that no longer exists was not shown |
| `98c9094d` (fixes) | 1 serious and 6 smaller findings. A faulty class of rows with a default row stopped the check instead of being listed |
| `57676498` (the last changes, and the merge with SDK-8.2c, NAV-2.8 and the .NET update) | 2 serious and 2 minor findings. A setting with many values could not be saved, because its column held 512 characters. A control could keep showing an old value on a page that does not draw itself again after a change. No current page is like that |
| `0e9aa12b` (fixes) | Nothing serious, 4 minor findings: one missing test, since added, and three remarks that needed no change |
| `f0dc44f3` (the setting names, and waits in tests) | 1 serious and 3 minor findings. A module whose own time limit was over 7 days or under 1 second also kept the settings page from being shown. Both hosts now refuse such a module when they start |
| `586af07d` (fixes) | Nothing serious, 3 minor findings: a message that said too much, and two sentences in the documents |

All are fixed, except the three remarks about `0e9aa12b` and one deliberate choice among the smaller findings of `d75fdb5a`. Most have a test.

## 7. Known limits

- Typing in a table slows down with its size. In the test browser, limited to two processors, a key took about 35 ms with 10 rows, 120 ms with 100 and 330 ms with 300.
- The audit row of a long selection of choices holds only the first 1,024 characters.
- A connector outside this repository whose field names are not usable stops the host when it is registered.
- Only forms with described inputs and the settings pages ask before leaving. Forms for users and roles, for example, do not.
- The direct start routes do not ask for the permissions that a procedure lists itself, and `POST /api/schedules` does not ask for permission to view the integration. Both are older than this change.
- A file for the class of a table's rows is ignored. It is reported only when all modules of its assembly are installed on the host.

## 8. Pull request and closure

Added after the merge.
