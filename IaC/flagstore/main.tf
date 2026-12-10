# One storage account holds every app's flags (docs/FLAGS.md): a table per app, rows keyed by environment, and an
# <app>audit table beside each. Apps read their own table with their own identity (each app's flags.tf grants Storage
# Table Data Reader; flagboard's is on the whole account); writers get Storage Table Data Contributor here. Nobody
# holds a key.

resource "azurerm_resource_group" "flags" {
  name     = "rg-flagboard-flagstore"
  location = var.location
}

resource "random_string" "suffix" {
  length  = 6
  upper   = false
  special = false

  lifecycle {
    # The value names the account. An import reads the other settings as their defaults, which would replace it.
    ignore_changes = all
  }
}

resource "azurerm_storage_account" "flags" {
  name                            = "stflags${random_string.suffix.result}"
  resource_group_name             = azurerm_resource_group.flags.name
  location                        = azurerm_resource_group.flags.location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  min_tls_version                 = "TLS1_2"
  https_traffic_only_enabled      = true
  shared_access_key_enabled       = false
  allow_nested_items_to_be_public = false
  default_to_oauth_authentication = true
}

resource "azapi_resource" "table" {
  for_each = toset(var.apps)

  type      = "Microsoft.Storage/storageAccounts/tableServices/tables@2023-05-01"
  name      = each.value
  parent_id = "${azurerm_storage_account.flags.id}/tableServices/default"
}

# Each app's audit trail, beside its own table: "<app>audit", keyed by the app. The apps list reads an app's last
# change from it. variables.tf keeps "<app>audit" a valid table name and no app's own table an audit table's name.
resource "azapi_resource" "audit_table" {
  for_each = toset(var.apps)

  type      = "Microsoft.Storage/storageAccounts/tableServices/tables@2023-05-01"
  name      = "${each.value}audit"
  parent_id = "${azurerm_storage_account.flags.id}/tableServices/default"
}

resource "azurerm_role_assignment" "writer" {
  for_each = var.writers

  scope                = azurerm_storage_account.flags.id
  role_definition_name = "Storage Table Data Contributor"
  principal_id         = each.value
}
