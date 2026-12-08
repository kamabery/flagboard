# Product: flagboard

## Purpose
Flagboard is the feature-flag admin app for the apps the factory builds (ai-factory roadmap spec 28). Each registered app has one Azure Table in a central storage account. Each row is a flag: PartitionKey = environment (preview, dev, staging, prod), RowKey = flag key, Enabled = bool, and a Description column holds the flag's manifest description. Apps read these rows through TableFlagProvider with a TTL cache. Flagboard lists the apps and shows each app's flags as a flag x environment grid. A FlagAdmin can toggle a flag, and each toggle is recorded in that app's audit table.

Flags are code-first: each app's `flags.json` defines them, and the factory registers the preview rows. Flagboard never creates or deletes flags. An app is registered through a Terraform variable (app name + identity principal id) in a separate root, IaC/flagstore, not in the UI. That root owns:
- the central storage account
- a table per app, and an audit table per app
- Table Data Reader for each app's identity on its own table
- Table Data Contributor for the register identity and for flagboard's identities

Kurt applies IaC/flagstore by hand once, after the bootstrap merges. The factory never applies it, and never applies prod. Until then, flagboard's previews run manifest-only. Each of flagboard's own features sits behind its own flag in flagboard's `flags.json`.

## Users
- As Kurt, the only real user, signed in with the FlagAdmin app role, I open flagboard to see an app's flags across environments and turn one on or off. The role comes from the template's [RequireRole] and the per-environment `auth_app_roles` tfvars: qa_user true on previews, Kurt's object id in prod.
- As any other signed-in user, without FlagAdmin, I can see the apps, the grid and the history read-only. The toggles are disabled for me.

## Home
- Home: redirect: `/` redirects to the apps list (`/apps`).

## Features

### Apps list
A read-only list of the registered apps in the central flag store. Each row shows:
- the app's name, linking to its grid
- its flag count: how many distinct flag keys it has
- how many flags are on in each environment, for example "prod 2/5 on"
- its last change: when and by whom it was last toggled, from its audit table

When no app is registered (IaC/flagstore not applied yet, or a manifest-only preview), the list explains that and says where to go: "No apps registered yet. Register one in IaC/flagstore (terraform variable), then apply." Out: registering, renaming or removing an app in the UI.

### Flag grid
For one app, a read-only grid with one row per flag and one column per environment. The columns come from the data: whatever PartitionKeys the app's table has. Each cell shows whether the flag is enabled there, and each flag shows its manifest description from the Description column on its table row. Out: creating, renaming or deleting flags (they are code-first, from `flags.json`).

### Toggle a flag
On the grid, a user with the FlagAdmin role can toggle a cell, which writes that row's Enabled. A toggle in prod asks for confirmation first ("Turn <flag> on in prod?"); toggles in other environments write at once. Each toggle writes an audit row to the app's own audit table: flag, environment, old value, new value, who (from the token) and when. A user without FlagAdmin sees the toggles disabled. Out: creating or deleting flags or rows.

### History
For one app, a history screen showing the newest 50 entries from its audit table: flag, environment, old value, new value, who and when, newest first. Read-only for everyone signed in. Out: paging, filters, and editing or deleting audit rows.

