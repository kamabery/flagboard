# IaC/flagstore: the flag store

One Azure storage account holds every app's feature flags: a table per app, its rows keyed by environment
(`preview`, `dev`, `staging`, `prod`). Flagboard reads and toggles them; each app reads its own table.
This root is apart from flagboard's own (`IaC/`) and is **applied by hand, once** (ai-factory spec 28, step 5e).

| What | Where |
| --- | --- |
| `rg-flagboard-flagstore`, `stflags<6>` in westus2 | `main.tf` |
| One table per app in `apps` | `main.tf`, `flagstore.auto.tfvars` |
| Storage Table Data Contributor for each of `writers` | `main.tf`, `flagstore.auto.tfvars` |
| Each app's `flags_table` value | `outputs.tf` |

The account refuses shared keys: every reader and writer signs in with Entra. An app's own `IaC/flags.tf` grants
its identity Storage Table Data Reader on its one table; this root grants the writers.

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
2. Flagboard toggles flags, so its API identity needs Storage Table Data Contributor on this account. That grant
   belongs in flagboard's own root, beside its identity, not here.
3. To register another app, add it to `apps`, apply, and put its `flags_table` value in that app's tfvars.
