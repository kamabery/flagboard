# Feature flags

Ship code dark, turn it on per environment without a deploy, and delete the flag once the feature is
settled. The scaffold does this with [OpenFeature](https://openfeature.dev): the API evaluates every flag,
and both front ends ask the API rather than a flag service of their own.

```
flags.json                       every flag: key, default, description, owner, created
        │
        ├── the API: AddFeatureFlags (servicedefaults)
        │     no store     → each flag is its flags.json default
        │     a store      → the Azure Table's rows for Flags:Environment, cached Flags:TtlSeconds (30)
        │
        ├── GET /api/flags            every flag, evaluated for this caller
        │     ├── React:  ApiFlagProvider (src/lib/flags.ts) + useBooleanFlagValue
        │     └── Blazor: IFlagClient.IsEnabledAsync
        │
        └── every evaluation is a feature_flag.evaluation event on the request's span
```

The sample is `apps.low-stock-filter`: off, `GET /Apps?lowStockOnly=true` ignores the parameter and
the UI shows no toggle; on, both filter to low stock. It is there to copy, then delete.

---

## Adding a flag

1. **Declare it in `flags.json`.** `default` is what every environment gets until a person turns it on:
   almost always `false`.

   ```json
   {
     "key": "tags-page",
     "description": "The tags page and its nav entry.",
     "default": false,
     "owner": "you",
     "created": "2026-12-04"
   }
   ```

2. **Read it with the key as a string literal**, at the one place the feature branches:

   | Where | Call |
   | --- | --- |
   | API | `await flags.GetBooleanValueAsync("tags-page", false, FlagContext.For(User), cancellationToken: ct)` (inject `IFeatureClient`) |
   | React | `const on = useBooleanFlagValue('tags-page', false)` |
   | Blazor | `await flags.IsEnabledAsync("tags-page")` (inject `IFlagClient`) |

   A key built at run time is invisible to the check below, so it would read as unused.

3. **Gate the server too**, not only the UI. A hidden button is not a disabled feature: the API must
   ignore or refuse the request while the flag is off, as `AppsController` does with `lowStockOnly`.

4. **Test both states.** Each front end's tests show how: a provider or `IFlagClient` substitute that
   answers on, then off.

The factory's gate runs `factory check flags`: every key read in code is in `flags.json`, every key in
`flags.json` is read somewhere outside the tests, no key twice. A spec that ships behind a flag names it
with `- Flag: <key>`, and its gate checks that key with `factory check flags --flag <key>`.

## Turning a flag on

With no flag store, a flag is its `flags.json` default everywhere: change the default and redeploy.

With a store, the value is a row in one Azure Table that every environment shares:
`PartitionKey` is the environment (`preview`, `dev`, `staging`, `prod`), `RowKey` the flag key, and
`Enabled` a boolean. Every `j<NNN>` preview reads the `preview` rows.

- **`flags register`** adds the rows a new flag is missing and never changes one that exists: `preview`
  starts on, so a factory job's preview exercises the new code, and every other environment starts at
  the default. It is the API itself, run with a verb:

  ```bash
  dotnet run --project src/flagboard.api -- flags register \
      --Flags:TableEndpoint=https://<account>.table.core.windows.net/ --Flags:TableName=flags
  ```

  It signs in with `DefaultAzureCredential`, so the caller needs Storage Table Data Contributor on the table,
  and the table must exist: only on Azurite does `flags register` create it.

- **To turn one on**, set its row's `Enabled` (the API sees it within `Flags:TtlSeconds`):

  ```bash
  az storage entity merge --auth-mode login --account-name <account> --table-name flags \
      --entity PartitionKey=staging RowKey=tags-page Enabled=true Enabled@odata.type=Edm.Boolean
  ```

## Locally

`aspire run` serves `flags.json`'s defaults and starts nothing extra, so a SQLite scaffold still needs no
Docker. To run the real table on Azurite instead, set `Flags:Store` to `azurite` in
`.aspire/appsettings.json` (or `Flags__Store=azurite` in the environment). The AppHost then starts the
emulator, runs `flags register` against it, and starts the API once that has finished. The API reads the
`dev` rows.

## In Azure

`IaC/flags.tf`. Set `flags_table` to the storage account and table, and the app identity gets Storage
Table Data Reader on that one table, nothing more. The API is then given `Flags__TableEndpoint`,
`Flags__TableName`, `Flags__Environment` and `AZURE_CLIENT_ID`. Unset, the default, the deployed API
serves `flags.json`'s defaults. Terraform does not create the table; it is shared by every
environment, so it outlives any one of them.

```hcl
flags_table = {
  storage_account_id = "/subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.Storage/storageAccounts/<account>"
  name               = "flags"
}
```

## In telemetry

The API's OpenFeature client has the `TraceEnricherHook`, so every evaluation adds a
`feature_flag.evaluation` event to the request's span, with `feature_flag.key`,
`feature_flag.result.value`, `feature_flag.result.variant`, `feature_flag.result.reason` and
`feature_flag.provider.name`. Application Insights keeps a span's events in `traces`, under the request's
`operation_Id`:

```kusto
traces
| where message == "feature_flag.evaluation"
| project timestamp, operation_Id,
          key = tostring(customDimensions["feature_flag.key"]),
          value = tostring(customDimensions["feature_flag.result.value"])
```

Most useful as the question "was the flag on for this failing request?": filter on its `operation_Id`.

## Removing a flag

A flag is debt from the day the feature is settled. When it is on everywhere and staying on:

1. Delete the off branch and the call, in the API and the UI.
2. Delete the key from `flags.json`. `factory check flags` fails until both are done, in either order,
   which is the point.
3. Its rows can stay in the table; nothing reads them.

To remove the sample: `flags.json`'s entry, the `lowStockOnly` parameter in `AppsController`,
`useLowStockFilter` (`src/components/apps/low-stock-filter.tsx`) or the Blazor toggle and its
ViewModel properties, and their tests. Keep `GET /api/flags`, the providers and `IFlagClient`: they are
the plumbing the next flag uses.
