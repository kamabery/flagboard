# Feature flags (docs/FLAGS.md). The flag store is one Azure Table that every environment shares, its rows keyed by
# environment; it is made and filled outside this configuration (`flags register`, the factory's deploy, the flagboard),
# so this file only lets the API read it (flagboard reads every app's table in the account, not only its own). With no var.flags_table there is no store: the API serves flags.json's
# defaults and nothing here is created.

locals {
  flags_store = var.flags_table != null

  # The rows this environment reads: the ones FlagRegistrar writes are preview, dev, staging and prod, and every
  # j<NNN> preview shares the preview rows.
  flags_environment = can(regex("^j[0-9]+$", var.environment)) ? "preview" : var.environment

  # Public cloud only: the account name is the id's last segment.
  flags_settings = local.flags_store ? {
    Flags__TableEndpoint = "https://${element(split("/", var.flags_table.storage_account_id), 8)}.table.core.windows.net/"
    Flags__TableName     = var.flags_table.name
    Flags__Environment   = local.flags_environment
  } : {}
}

# Read only, on the whole flag store account: flagboard lists the registered apps by listing the account's tables and
# reads each app's table and its <app>audit table (IaC/flagstore). Reader, never Contributor: this grant writes nothing.
resource "azurerm_role_assignment" "flags_reader" {
  count                = local.flags_store ? 1 : 0
  scope                = var.flags_table.storage_account_id
  role_definition_name = "Storage Table Data Reader"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}
