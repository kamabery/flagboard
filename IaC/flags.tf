# Feature flags (docs/FLAGS.md). The flag store is one Azure Table that every environment shares, its rows keyed by
# environment; it is made and filled outside this configuration (`flags register`, the factory's deploy, the flagboard),
# so this file only lets the API read and write it (flagboard reads every app's table in the account, not only its own,
# and toggles their flags). With no var.flags_table there is no store: the API serves flags.json's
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

# Read and write, on the whole flag store account: flagboard lists the registered apps by listing the account's tables,
# reads each app's table and its <app>audit table (IaC/flagstore), and toggles a flag (J-053, behind flag-toggle) by
# writing an audit row to <app>audit and then the flag's row. Contributor covers everything Reader did. It applies
# whether flag-toggle is on or not: the API's flag and its FlagAdmin role check are what gate the writes.
# The address keeps its old name (it was Reader until J-053), so the tests and state that name it stay valid.
resource "azurerm_role_assignment" "flags_reader" {
  count                = local.flags_store ? 1 : 0
  scope                = var.flags_table.storage_account_id
  role_definition_name = "Storage Table Data Contributor"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}
