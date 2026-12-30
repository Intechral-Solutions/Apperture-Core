# How module settings are stored

A module describes its settings as a class ([how](./module-authoring-guide.md#describe-settings-and-connections)). Each saved value is one row for the integration in `PlatformSettingValues`, under the setting's name, as JSON.

| Type | Stored as |
| --- | --- |
| Text, long text, choice | Text |
| Yes or no | `true` or `false` |
| Whole number, decimal | Number, never rounded. Rows saved before INP-1.1b may hold a decimal as text, which is still read |
| Date, time, date and time | Text, such as `2026-01-31`, `14:30:00`, `2026-01-31T14:30:00+00:00` |
| Duration | Text, `[days.]hh:mm:ss` |
| Web address | Text, a full `http` or `https` address without a user name or password |
| Time zone | Text, the zone's name, such as `Australia/Sydney` |
| Secret | A reference. The secret itself is in the secret store, and the API reports only whether it is set |

## Rules

1. **Before saving**, the value is read as its declared type and checked against its limits and choices. A value that fails is refused with the reason, and nothing is saved or audited.
2. **A saved value that no longer passes**, for example after an update of the module, is kept. The settings page shows it as it was saved, with the reason. `problem` in the API response holds that reason.
3. **Readiness.** Such a value blocks each procedure that needs the setting. For any other procedure it is an advisory.
4. **In a step**, `ReadSettingsAsync<T>()` fails and names the setting. The default is used only when nothing is saved.
5. **One module's settings.** An integration lists and accepts its own module's settings and Apperture's own integration settings. A value saved earlier for another module's setting stays in the database and is not shown.

One piece of code reads saved values: `PlatformSettingsValueCodec`, with the rules in `Apperture.Shared.Kernel.Inputs`.

## Related

- [Endpoint map](./integration-configuration-endpoint-map.md)
- [Operator guide](./integration-configuration-operator-guide.md)
