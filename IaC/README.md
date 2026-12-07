# IaC

Terraform for Azure. Everything the application needs to run outside `aspire run`: the API and the
optional events service on **Azure Container Apps**, the front ends on **Azure Static Web Apps**,
the data store that matches the EF provider this project was scaffolded with, and - with the events
slice - **Azure Service Bus** plus an **Azure Functions** consumer that scales with the queue.

Terraform loads every `*.tf` in this directory, which is why the add-ons need no merge step: the
React front end is `frontend.react.tf`, the events slice is `containerapp.events.tf`,
`servicebus.tf` and `functions.tf`, and a scaffold simply has the files for the pieces it has.

## What gets created

```
resource group
├── log analytics workspace + application insights     observability.tf
├── user-assigned managed identity                     identity.tf
├── container registry                     (AcrPull)   registry.tf
├── key vault                  (Secrets User/Officer)  keyvault.tf
├── container apps environment                         containerapps.tf
│   ├── container app: api           external ingress  containerapp.api.tf
│   └── container app: events        internal ingress  containerapp.events.tf   (events only)
├── database                                           database.tf -> modules/database-*
│   └── appdb, and eventstore when include_events
├── service bus namespace + app-completed queue       servicebus.tf            (events only)
├── function app: consumer   Flex Consumption + storage functions.tf             (events only)
├── role: read the shared feature flag table             flags.tf                 (flags_table set)
├── app service F1 plan + web app: api, serving the UI  appservice.tf            (appservice-free only)
├── static web app: react           Standard + linked  frontend.react.tf        (react only)
└── static web app: blazor          Free, cross-origin frontend.blazor-web.tf   (blazor web only)
```

## Decisions this encodes

| | |
| --- | --- |
| **Front end to API** | A scaffold has one front end. React's Static Web App **links** the API container app as a backend, so the browser calls a same-origin `/api` — the same shape Vite's proxy gives in development. Blazor WebAssembly instead calls the API's own address cross-origin, which is also what it does in development, and is why it is the one client that needs CORS. Each deployed front end therefore reaches the API the same way it does locally. |
| **Network** | Public endpoints with firewall rules. No VNet, no private endpoints, no private DNS. Cheap, fast to apply, and reachable from a laptop — which is what a scaffold should be. Moving to private networking is a real change, not a flag. |
| **Identity** | One user-assigned managed identity, granted `AcrPull`, `Key Vault Secrets User`, `Azure Service Bus Data Owner` and, on the Functions storage account, `Storage Blob Data Owner`, and, when `flags_table` names a feature flag store, `Storage Table Data Reader` on that one table (`flags.tf`). Database credentials are generated here, stored in Key Vault, and referenced by the container apps by URI. No credential is an app setting. |
| **State** | HCP Terraform. `backend.tf` is an empty `cloud {}` block; the organization, project and workspace come from `TF_CLOUD_ORGANIZATION`, `TF_CLOUD_PROJECT` and `TF_WORKSPACE`, so nothing about who runs it is baked into a scaffold. Runs execute in HCP with dynamic Azure credentials. A gitignored `backend_override.tf` with `backend "local" {}` gives local state for experiments. |
| **Environments** | `envs/dev.tfvars` and `envs/staging.tfvars`, plus `envs/ephemeral.tfvars` for a factory job's preview (`environment = j<NNN>`, scale to zero, tagged `ephemeral`). One HCP workspace per environment, `<repository>-<environment>`. **No production**: `guards.tf` refuses `prod`, and nothing here deploys one. `RESOURCE-MAP.md` lists the Azure twin of every local resource; `aspire-addon infra check` enforces it and `infra adopt` brings an older scaffold's pack-owned infra files forward. |
| **Deploying** | `.github/workflows/deploy.yml`, dispatch only. Merging to `main` deploys nothing; dev and staging are ready and wait for a person to run them. |
| **Messaging** | Deployed, the events service publishes `AppCompletedV1` to Service Bus on every event store (`events_transport` defaults to `azureservicebus`), through its own outbox. The **only** consumer is an Azure Function on **Flex Consumption**: target-based scaling divides the queue length by `maxConcurrentCalls` in the project's `host.json`, up to `functions_max_instances`, and scales to zero when the queue is empty. The events service keeps `min_replicas = 1` for its projection daemon; the consumer does not inherit that. It reaches its storage and the namespace with the same managed identity, so there is no connection string anywhere. |

## Apply it

Normally the deploy workflow does this. By hand:

```bash
az login                                   # for the image build and schema steps below
terraform login                            # HCP Terraform

export TF_CLOUD_ORGANIZATION=<org>
export TF_CLOUD_PROJECT=<repository>
export TF_WORKSPACE=<repository>-dev

terraform init
terraform apply -var-file=envs/dev.tfvars
```

`terraform test -var-file=envs/ephemeral.tfvars` (after `terraform init -backend=false`) checks
the ephemeral contract offline, with every provider mocked.

The first apply runs a public placeholder image, because nothing has been pushed to the registry
yet. Then build and push, and apply again with a tag:

```bash
ACR=$(terraform output -raw acr_name)
az acr build -r "$ACR" -t <name>-api:v1 -f src/<name>.api/Dockerfile .

terraform apply -var-file=envs/dev.tfvars -var="image_tag=v1"
```

### Schema

**Nothing migrates the database for you.** `InitializeDatabaseAsync` applies migrations in
Development only, deliberately — a deployment must not apply an unreviewed schema change, and
concurrent replicas would race. Run it from your pipeline or by hand:

```bash
KV=$(terraform output -raw key_vault_name)
CONN=$(az keyvault secret show --vault-name "$KV" --name appdb-connection --query value -o tsv)

dotnet ef database update \
  --project src/<name>.api.migrations.<provider> \
  --startup-project src/<name>.api \
  --connection "$CONN"
```

Your own address is not covered by the database's `AllowAzureServices` rule. Add it to
`db_allowed_ip_ranges` in the tfvars first, or the command hangs and then times out.

### Front ends

```bash
npm --prefix src/ui/react run build
swa deploy src/ui/react/dist --deployment-token "$(terraform output -raw react_api_key)" --env production
```

## Setting up the deploy workflow

`.github/workflows/deploy.yml` needs an HCP Terraform organization, two Entra app registrations and a
GitHub environment. Nothing else; this is the whole list. For environment `dev` of a repository
`<owner>/<repo>`:

1. **HCP Terraform.** An organization, a team token for it, a project named `<repo>`, and a workspace
   `<repo>-dev` in that project, execution mode remote. A variable set applied to the project:

   | Key | Category | Value |
   | --- | --- | --- |
   | `TFC_AZURE_PROVIDER_AUTH` | env | `true` |
   | `TFC_AZURE_RUN_CLIENT_ID` | env | the HCP app's client id (step 2) |
   | `ARM_SUBSCRIPTION_ID`, `ARM_TENANT_ID` | env | the target subscription and its tenant |
   | `deployer_object_id` | terraform | the GitHub app's service principal object id (step 3) |

   One dynamic-credential configuration is enough; `providers.tf` reads it either way.
2. **An Entra app for HCP.** Contributor and User Access Administrator on the subscription (Terraform
   creates role assignments). Two federated credentials, issuer `https://app.terraform.io`, audience
   `api://AzureADTokenExchange`, subjects
   `organization:<org>:project:<repo>:workspace:<repo>-dev:run_phase:plan` and the same ending
   `run_phase:apply`.
3. **An Entra app for GitHub Actions.** Contributor on the subscription: it builds images, opens the
   database firewall for the runner and reads the connection string, which `deployer_object_id`
   grants. One federated credential, issuer `https://token.actions.githubusercontent.com`, subject
   `<sub_claim_prefix>:environment:dev` - read the prefix first (see below), because a new repository
   presents an immutable one.
4. **GitHub.** An environment `dev` with variables `AZURE_CLIENT_ID` (the GitHub app),
   `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID`, and the secret `TF_API_TOKEN` (the HCP token). A
   repository variable `TF_CLOUD_ORGANIZATION`.
5. **The region.** Every environment defaults to `centralus`. `eastus2` refuses `Standard_B1ms`
   Postgres on some subscriptions (`SkuNotAvailable`) even though `az postgres flexible-server
   list-skus` lists it, and B1ms is the cheapest size there is. Before choosing another region, try
   creating a B1ms server there once: the SKU list cannot tell you.

Then run the workflow with `environment = dev`, and smoke-test through `<react_url>/api/...`. To tear
down, queue a destroy run on the workspace. dev keeps the refusal described below, so the resource
group is not deleted while Azure's `Failure Anomalies` alert rule is in it: delete that rule while the
destroy runs, not only before it, because Azure can create it ten minutes or more after Application
Insights.

## On the platform

A `j<NNN>` preview runs on the factory's shared platform when the HCP variable set carries `platform`
(the factory's `setup-platform.ps1` puts it there) and the preview is in the platform's region. It then
creates no Container Apps environment, Log Analytics workspace, Key Vault or database server, which is
most of what makes a preview slow. dev, staging and `use_platform = false` keep a full stack.

- What must be unique there carries the preview's id: container apps (`ca-<name>-<env>-api`), secrets
  (`<name>-<env>-appdb-connection`), databases (`<name>_<env>_appdb`) and the SQLite share's environment
  storage.
- The app's identity is granted its own secrets, one by one, and never the shared vault.
- **Its Postgres login is not in Terraform.** HCP's runners sit outside Azure and the firewall keeps them
  out, so `deploy.yml` creates `preview_<name>_<env>` from the GitHub runner, which it has just let in.
  The password comes from the connection string Terraform wrote. It gets each database and an explicit
  grant on its `public` schema, which on Azure belongs to `azure_pg_admin`, not the database's owner. A destroy runs in HCP and cannot drop the
  role, so each deploy drops the `preview_*` roles that own no database.

## Hosting on App Service F1

`hosting = "appservice-free"` (default `"containerapps"`) puts the API on one Linux **App Service F1** plan and web app
per environment, a `j<NNN>` preview included (`appservice.tf`), and plans no Container Apps environment, container app,
registry or Static Web App. It is free, and meant for one small app with light traffic that tolerates cold starts.

- **Set it with `location = "westus2"`** in `envs/<environment>.tfvars`. F1 quota is per region, and the factory's
  subscription has it in westus2 only (zero in centralus, eastus and eastus2).
- **The API is deployed as code**, a zip of `dotnet publish -r linux-x64 --self-contained false`, on the .NET 10
  stack. There is no image and no registry. `deploy.yml` reads `hosting` from the environment's tfvars, builds the
  UI into the zip's `wwwroot`, deploys it with `az webapp deploy` and waits up to two minutes for `/alive`. It
  always takes the full path, since the UI ships inside the API.
- **The API serves the UI.** The React `dist`, or Blazor WebAssembly's published `wwwroot`, goes into the API's
  `wwwroot` on the same origin, so there is no linked backend and no CORS. `react_url` and `blazor_web_url` are the
  web app's address.
- **The data store:** `dbProvider` none (a Table in its own keyless account, `modules/database-none`, on the Azure
  Verified storage module because azurerm's own account cannot refresh a keyless one), postgres or sqlserver.
  `guards.tf` refuses sqlite, whose file share mounts into Container Apps, and the events slice, which needs them.
- **Limits:** F1 has no always-on, 60 CPU-minutes a day and 1 GB. The first request after idle takes 35-45 s,
  about 31 s of it the platform's start, so a smoke or a telemetry check must allow 60 s. Custom domains are not
  supported on F1.
- Each start logs a `GET /robots933456.txt` 404: that is App Service's warm-up probe, not the application.

## Things that will bite you

- **The linked backend keeps the `/api` prefix; Vite's proxy and Aspire's YARP strip it.** The
  Static Web App forwards `/api/Apps` to the container app as `/api/Apps`, so `Program.cs`
  calls `app.UsePathBase("/api")` (then `app.UseRouting()`) to serve every route both ways. Linking
  also puts the API behind the Static Web App's auth: its own `api_url` answers 401 (or 400) to
  everyone else, so smoke-test it through `<react_url>/api/...`. A Blazor scaffold's API has no
  linked backend and stays directly reachable.
- **Azure adds to the resource group behind Terraform's back.** Minutes after Application Insights
  is created, Azure gives it a `Failure Anomalies` smart-detector alert rule that is not in the
  state, and azurerm refuses to delete a resource group that still holds anything. `providers.tf`
  lets a `j<NNN>` preview's destroy take it; dev and staging keep the refusal, so destroying one of
  those means deleting that rule first.
- **Probes hit `/alive`, never `/health` or `/openapi/v1.json`.** `MapDefaultEndpoints()` maps both
  health endpoints in every environment (the factory's smoke check reads `/health`). `/health`
  includes the database check, so a probe on it restarts a healthy container whenever the database
  blips; `/openapi/v1.json` is traced, so a probe on it every 10 s floods Application Insights'
  Transactions. `/alive` runs only the self check and is excluded from tracing. Scaffolds older than
  2026-11-30 map `/alive` in Development only; there, a probe on it fails every revision.
  Scaffolds older than 2026-10-24 map `/health` in Development only, where a `/health` probe fails
  every revision and the dashboard blames the image.
- **With more than one dynamic-credential configuration, HCP stops configuring the providers.** The
  factory's variable set carries a tagged `EXTERNAL` configuration for the auth add-on, and that
  puts every project in HCP's multiple-configuration mode, with or without the add-on. Each provider
  must then say `use_oidc` and read its token and client id from `var.tfc_azure_dynamic_credentials`,
  as `providers.tf` does for `azurerm` and `azapi`. Leave that out and azurerm falls back to the
  Azure CLI, which HCP's runners do not have: `exec: "az": executable file not found in $PATH`.
  Offline `terraform test` cannot catch this; only a real HCP run can.
- **New GitHub repos present an immutable OIDC subject.** `azure/login` sends
  `repo:<owner>@<id>/<name>@<id>:environment:preview`, not `repo:<owner>/<name>:...`, and a
  federated credential for the plain form fails with `AADSTS700213`. Read the repo's format from
  `GET /repos/<o>/<n>/actions/oidc/customization/sub` (`sub_claim_prefix`) before registering one.
- **The Blazor WebAssembly front end needs a second apply.** `containerapp.api.tf` is part of the
  base scaffold and cannot reference a resource declared in an add-on file, so the Static Web App's
  hostname reaches `Cors:AllowedOrigins` only after it exists. Apply, copy `blazor_web_url` into
  `cors_allowed_origins`, apply again. Skip it and the API logs healthy 200s while every request
  fails in the browser — the failure `WarnOnMissingCorsOrigins` exists to warn about.
- **`ApiBaseAddress` is a static file.** The WebAssembly host reads
  `wwwroot/appsettings.json` in the browser, and it has `http://localhost:5058` baked in. Rewrite it
  to `api_url` before uploading; the deploy workflow does.
- **Choosing SQLite is choosing one replica.** SQLite has a single writer, so the module reports
  `single_writer = true` and both container apps pin `max_replicas = 1`. The file lives on an Azure
  Files share; a container's own filesystem is wiped on every revision.
- **The Functions consumer deploys as a zip, not an image.** Flex Consumption runs code from the
  `deployment` blob container in its own storage account, so it has no image in the registry. The
  workflow publishes it after the apply that creates the app:
  `az functionapp deployment source config-zip -g <rg> -n $(terraform output -raw function_app_name) --src <zip>`.
- **Flex Consumption is not offered in every region.** If the `FC1` service plan fails to create,
  check `az functionapp list-flexconsumption-locations` before anything else.
- **Never add a Service Bus listener to the events service.** The Function is the queue's only
  consumer; a second one competes with it, and each quietly receives about half of the messages.
- **`AllowAzureServices` admits any Azure resource, in any tenant.** That is the cost of having no
  VNet. The generated credential in Key Vault is what actually gates access.
- **Never use HCL's string-rendering function here** - the one that reads a file and interpolates
  variables into it. These files come from a `dotnet new` scaffold whose source name is a bare word
  that appears in that function's own name, so substitution would corrupt every call - and would
  corrupt this sentence too if it named it. Use `file()` with `replace()`, or a heredoc.
