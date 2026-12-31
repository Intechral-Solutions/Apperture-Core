# Operator input conventions

How a module asks people for values, and what Apperture does with the answers. This is the approved direction for RC1 (INP-1, [program gate](../01-architecture/rc1-program-gate.md) section 6.10).

**Built today:** launch inputs (INP-1.1a), the settings and connections of an integration (INP-1.1b), each described by a class, and one way to work out the values of a run, whoever starts it (INP-1.2). One form library draws them all, with a control for each type, and an input file adds groups, wording and stricter limits (INP-1.3). The module authoring guide shows how to write them: [launch inputs](module-authoring-guide.md#launch-inputs-operations-and-procedures), [the input file](module-authoring-guide.md#the-input-file), [settings and connections](module-authoring-guide.md#describe-settings-and-connections). Everything else here is planned, and names in samples of later packages are proposals.

## Main rule

A module describes the inputs it needs once, as an **input specification**. The form, the server check, schedules and the running step all use it. A screen can only propose values. It never saves them itself: every value passes the same server checks, whether it came from a form, a custom view, a schedule or an API call.

"Input specification" is the term, because "template" already means a notification template.

## Three levels for module authors

| Level | Use it for | The author writes | Apperture provides |
|---|---|---|---|
| 1. Attributes | Simple settings and launch forms | A C# class with labels and limits | The whole form |
| 2. Input file | Groups, wording and stricter limits (INP-1.3). Conditions, lookups and wizards come later | A JSON file beside the class | The whole form |
| 3. Custom view (INP-1.6) | A screen the platform form cannot express | HTML, CSS and JavaScript | An isolated frame, checks and saving |

Each level builds on the one below, so a module can move up without rewriting what it has.

- The class owns names, types, defaults and basic limits, and the columns of a table. The file adds groups and wording, and later lookups and conditions.
- The file may tighten a rule. It never loosens one or changes a type.
- An unknown field or setting name in the file stops the module from loading, with a message that names it.
- A custom view names its fallback: `platform` (Apperture's own form) or `none`, with a reason, when the standard form would mislead.

## Custom views

RC1 supports HTML in an isolated frame. Modules cannot supply Razor components: those would run inside the management app with everything the signed-in operator can do.

- Scripts may run, but the frame has no access to the operator's session and is never given same-origin access.
- It has its own route and headers, makes no network calls and does not navigate. It asks Apperture for lookups.
- It never receives secrets, and secret fields are not offered beside it.
- The review and submit buttons belong to Apperture.

RC1 modules are trusted. Defences against deliberately hostile views, and their separate security review, come later.

## Field types

| Group | Types for RC1 |
|---|---|
| Text | Short text, long text, email address, web address |
| Numbers | Whole number, decimal, money |
| Dates and time | Date, time, date and time with time zone, duration, relative date such as "yesterday" |
| Choices | Yes or no, one choice, several choices, live lookup |
| Structured | List of values, grid of rows |
| Platform references | Secret, connection, approved file location, earlier run |

INP-1.1a provides short and long text, whole number, decimal, yes or no, one choice, date, time, date and time with offset, and duration. INP-1.1b adds web address, time zone and, for settings only, secret. INP-1.3 adds email address, money, several choices, a list of values and a grid of rows. The platform owns the list, and later systems add to it.

The values of a list and the cells of a grid follow the rules of their own type. Blank ones are left out, and no input holds more than 1000. A connection field cannot hold several values or an amount of money.

Each type has its own control in every form:

| Type | Control |
|---|---|
| Date, time, date and time | The browser's picker. A date and time is shown and typed on the operator's own clock, whose time zone is named beside it, and saved with its offset |
| Yes or no | Two buttons, so that "not chosen" can be seen |
| One choice | A list with the module's labels |
| Whole number, decimal | A text box, so that long numbers are not rounded and a typing error stays visible |
| Time zone | A text box that suggests the known names |
| Email address | A text box for one address |
| Money | A text box with the currency beside it. The module names the currency, and nobody can choose another |
| Several choices | One checkbox for each choice |
| List of values | A text box with one value on each line |
| Grid of rows | A table with the control of each column, and buttons to add and remove rows |
| Secret | A password box. A stored value is never shown |

The form uses the server's own check while the operator types. A value left alone is not sent, so the run follows the setting. A chosen value stays when the setting changes later. On a schedule, "Keep this value" fixes a value that equals the setting today. "Use the setting" or "Use the default" undoes the choice. File upload, approver and recurrence are reserved for later.

## Rules for values

1. **Order.** An operator's value beats a saved setting, which beats the module's default. The run records each value and its source. This holds for every way to start a run, schedules included.
2. **Server check.** Types, limits, conditions, lookups and permissions are checked at submission, even if the form already checked them.
3. **No magic numbers.** "No limit" is an explicit choice, never a zero.
4. **Secrets.** A secret is always a reference. A launch form can offer a saved secret but never accepts a typed one.
5. **Consequences first.** A procedure that changes outside data can supply a preview, such as "75 files, oldest from March", shown before launch.
6. **Changes over time.** Adding an optional field is safe. Renaming one must state its old name. A schedule whose saved values no longer fit starts no run, names the input, and runs again at its next time once it is corrected.

## Wizards (INP-1.5)

A wizard is an ordered list of specifications in the input file. Each step saves something real, such as a connection, or holds its values until the end. The last step reviews everything, then saves or launches. Steps can be conditional. There is no separate workflow engine behind them.

## What a module needs

Before a module is enabled, one read-only page lists what it needs, why, and what is connected or missing here. Permission for the module to use something and permission for people to use the module are shown separately.

Module code runs inside Apperture's own processes with their full access. The page therefore marks each line as **enforced** or **declared only**. Installing only trusted modules is the main protection. Operator acceptance and refusal of undeclared use come after RC1.

## Ways to open a form

Every trigger opens the same form through one kind of link. The link says which inputs are needed and for what. It never carries values or grants access.

| Trigger | Opens |
|---|---|
| An operator chooses a procedure | Launch form or wizard |
| A module is set up, or a setting is missing | Setup wizard, or the setting concerned |
| A schedule is created or edited | Launch form with saved values |
| A notice about a broken connection or setting | The field to correct |
| A run or item failed because of a value | The form with the failed values, then retry |
| A run needs an answer | The form for that step (INP-1.7) |

## Moving to, from and between forms

An operator arrives knowing why they are there, leaves to the place that makes sense next, and never loses typed values by navigating.

- **Arriving.** The link names the form, the item and where the operator came from, by id only, so refresh and sharing work. The form states the reason and opens at the field that caused the visit. If things have changed, it says so plainly.
- **Leaving.** A launch leads to the new run. A fixed setting leads back, with the check run again. An answered run leads to that run. Cancel leads back.
- **Unsaved values.** Leaving asks first. The browser's Back button never submits twice.
- **Side trips (INP-1.5).** A form saves a private draft while the operator creates a connection, for example, and returns with the values kept. Drafts belong to one person, expire and never contain secrets.
- **Related items.** A form links to its integration, connection, schedule and runs when the operator may open them.

Forms follow the working-trail rules of NAV-3: a form is a page under the item that opened it, not a context switch.

## Runs that wait for an answer (INP-1.7)

A run can stop between steps, notify someone, collect the answer through the same form and continue.

| Question | Rule |
|---|---|
| Who is notified? | People who may answer and are subscribed. If nobody qualifies, platform administrators are told at once |
| What if the notice is missed? | The request also appears on the run and in a "waiting for input" list |
| Who may answer? | People with the permission the module names, or else those who may launch the procedure. It is checked again on submission |
| What if two people answer? | The first valid answer counts. The second person sees who answered |
| What if nobody answers? | One reminder halfway. At the deadline, 3 days unless the module sets another, the run ends as **expired**. Silence is never approval |
| What if the run is cancelled? | The request closes and its link says so. Completed steps are not undone |
| What if Apperture restarts? | Request and progress are saved, so nothing is lost or repeated |
| What if the module is updated? | If the old answer form no longer fits, the run is held for an operator |
| What if the next scheduled time arrives? | No second run starts while the first waits, and the skipped run is reported |

RC1 covers one answer for one waiting workflow. Approval queues, bulk approval, several approvers and answering by email come later.

## Not reduced by module trust

- People's permissions are checked on every page and action.
- The server checks every submitted value.
- Secrets are never sent to a form or written to a log.
- A module with faulty input definitions does not load.
