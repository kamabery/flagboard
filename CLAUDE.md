# flagboard

Aspire AppHost (`.aspire/apphost.cs`), ASP.NET Core API, `App` resource in an Azure Table (data store
`none`), React front end, sign-in (Keycloak locally, Entra External ID in Azure), hosted on App
Service F1. See `README.md` for layout and commands.

## Rules

- **The data store is baked in: `none`, an Azure Table** (Azurite locally, a keyless storage account
  in Azure, `IaC/modules/database-none`). There is no EF Core, no DbContext and no migrations.
  Changing the store is a code change, and means changing `IaC/database.tf`'s module `source` with it.
- `AppSeeder` checks staleness, not emptiness, because the emulator's data outlives `aspire stop`.
- **`contracts/api.openapi.json` is the contract, and it is generated.** The React types
  (`src/ui/react/src/lib/api.generated.ts`) come from it; never declare a DTO by hand or edit either
  file. The loop: change the endpoint →
  `UPDATE_CONTRACT=1 dotnet test tests/flagboard.api.tests --filter "Category=ContractTest"` →
  `npm --prefix src/ui/react run api:types`. `ContractTests` catches a forgotten first step; only the
  compiler catches a forgotten second. Recipe: `docs/ADDING-A-RESOURCE.md`.
- **Every action needs `[ProducesResponseType<T>]`.** Without it the response has no schema and the
  generated client gets an untyped member; `ContractTests` fails over it (which is why
  `HarnessController` returns a declared record, not an anonymous type).
- The codegen never runs during a build, and its output is committed, so the React app builds with
  no .NET SDK. Don't wire it into a build.
- **The `App` resource is the place to start editing.** It is a working vertical slice, not a sample
  to delete: rename it, reshape it, or add a second resource with `docs/ADDING-A-RESOURCE.md`.
- **Feature flags are declared in `flags.json` and read with a literal key**
  (`GetBooleanValueAsync("…"`, `useBooleanFlagValue('…'`, `IsEnabledAsync("…"`): `factory check flags`
  fails on a key used but undeclared, or declared but unused, and cannot see a key built at run time.
  The API gates a feature too, not only the UI. A settled flag is deleted, code and entry both. See
  `docs/FLAGS.md`.
- **Never edit `src/ui/react/src/routeTree.gen.ts`.** If `tsc` fails on a new route, run
  `npx vite build` once so the router plugin regenerates it.
- **The design system is `docs/DESIGN.md`**, rendered live at `/styleguide` (dev builds only). Compose
  from `src/ui/react/src/components/ui/`, never use a raw value (`bg-slate-800`, `rounded-lg`), and add
  a missing variant to the style guide first rather than to one screen.
- The React app reaches the API through Vite's `/api` proxy locally and through the API's own
  `wwwroot` on App Service, so it is same-origin both ways and needs no CORS entry.
- `npm run lint` is oxlint plus the design-token check; `noUnusedLocals` is on.
- **Sign-in:** reads are anonymous, every POST/PUT/PATCH/DELETE needs a signed-in user; opt a write
  out with `[AllowAnonymous]`. App roles use `[RequireRole("<Role>")]`, declared per environment in
  `IaC/envs/<env>.tfvars` (`auth_app_roles`) and locally as a `spa` client role in
  `.aspire/keycloak/app-realm.json`. Keycloak's port 8080 is pinned because a token's issuer is the URL
  the browser used. The API only sees `Auth:*`; it does not know which provider it has.
- The API's `http` launch profile (port 5058) is pinned. Don't add `UseHttpsRedirection`.
- **`IaC/` is Terraform for Azure.** Probes target `/alive`, never `/health` (it includes the store
  check) or `/openapi/v1.json` (it is traced). Never put a `//#if` region in a `.tf` file or use
  `templatefile()`. An output added to `modules/database-none` has no sibling module to keep it honest.
  Hosting is `appservice-free` in every environment, which needs `location = "westus2"` and refuses
  the events slice. `aspire-addon infra check` proves every AppHost resource has its Azure twin.
