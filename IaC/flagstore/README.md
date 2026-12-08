# IaC/flagstore: the flag store

One Azure storage account holds every app's feature flags: a table per app, its rows keyed by environment
(`preview`, `dev`, `staging`, `prod`). Flagboard reads and toggles them; each app reads its own table.
This root is apart from flagboard's own (`IaC/`) and is **applied by hand, once** (ai-factory spec 28, step 5e).

| What | Where |
| --- | --- |
| `rg-flagboard-flagstore`, `stflags<6>` in westus2 | `main.tf` |
| One table per app in `apps`, named after the app | `main.tf`, `flagstore.auto.tfvars` |
| One audit table per app, named `<app>audit` (`flagboard` gets `flagboardaudit`) | `main.tf` |
| Storage Table Data Contributor for each of `writers` | `main.tf`, `flagstore.auto.tfvars` |
| Each app's `flags_table` value (its own table, never its audit table) | `outputs.tf` |

Each app gets two tables: its own, holding its flag rows, and `<app>audit` beside it, from which flagboard's apps
list reads the app's last change. So an app name may not end in `audit` (in any case: Azure table names ignore
case, and `todoaudit` would be the audit table of an app named `todo`), and may be at most 58 characters, so that
`<app>audit` is still a valid table name (63 at most). `variables.tf` refuses either.

The account refuses shared keys: every reader and writer signs in with Entra. Flagboard lists the registered apps by
listing this account's tables, so its read grant is on the whole account, not one table: Storage Table Data Reader
for flagboard's API identity, scoped to the account, now lives in flagboard's `IaC/flags.tf` (from its
`flags_table` value), not here. Another app's own `IaC/flags.tf` grants its identity Storage Table Data Reader;
this root grants the writers.

## Apply

State is in HCP Terraform, workspace `flagboard-flagstore` in flagboard's project. That project's variable set
(`factory-azure`) holds the Azure credentials, so you need no Azure secret, only `terraform login`. The factory
creates the project at flagboard's first preview deploy, so apply after that.

```powershell
cd IaC/flagstore
terraform test
$env:TF_CLOUD_ORGANIZATION = "<HCP_ORG>"
$env:TF_CLOUD_PROJECT      = "flagboard"
$env:TF_WORKSPACE          = "flagboard-flagstore"
terraform init
terraform apply
terraform output flags_table
```

## Then

1. Point flagboard at its table: copy `flags_table["flagboard"]` into `IaC/envs/ephemeral.tfvars` (and `dev`,
   `staging` when those deploy) as `flags_table = { storage_account_id = "...", name = "flagboard" }`, in a human
   commit. From the next preview on, the factory's deploy writes that preview's flag rows (step 6a).
   With that value set, flagboard's `IaC/flags.tf` grants its API identity Storage Table Data Reader on this account.
2. Flagboard will toggle flags, so its API identity will need Storage Table Data Contributor on this account. That
   upgrade of the read grant belongs in flagboard's own root (`IaC/flags.tf`), beside its identity, not here.
3. To register another app, add it to `apps` (a name that does not end in `audit`), apply, and put its
   `flags_table` value in that app's tfvars. The apply makes its `<app>audit` table too.
