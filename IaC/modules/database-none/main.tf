# No SQL database (dbProvider none) - the Apps live in an Azure Table, exactly as they live in Azurite's under the
# AppHost. TableAppRepository reads and writes the table as the app identity, so the account takes no shared key
# and nothing here is a credential.
#
# The account is the Azure Verified Module, which is azapi underneath. azurerm's own storage account reads the file
# service's properties on every refresh, and a keyless account answered that with 404 in spec B's live F1 proof, so
# azurerm could neither create nor refresh it.
#
# Nothing creates the table at startup outside Development, so it is made here. It scales out: a table has no single
# writer, and there is nothing to mount.

data "azurerm_client_config" "current" {}

module "storage" {
  source  = "Azure/avm-res-storage-storageaccount/azurerm"
  version = "0.11.0"

  name      = substr("st${var.short_name}${var.environment}${var.suffix}", 0, 24)
  location  = var.location
  parent_id = "/subscriptions/${data.azurerm_client_config.current.subscription_id}/resourceGroups/${var.resource_group_name}"

  account_replication_type  = "LRS"
  shared_access_key_enabled = false
  min_tls_version           = "TLS1_2"

  # Public with no firewall, like every other store here (README.md, "Network"): App Service F1 has no VNet.
  public_network_access_enabled = true
  network_rules                 = null

  enable_telemetry = false
  tags             = var.tags

  # The API writes Apps: Table Data Contributor for the app identity, scoped to the one table.
  tables = {
    data = {
      name = "apps"
      role_assignments = {
        app = {
          role_definition_id_or_name = "Storage Table Data Contributor"
          principal_id               = var.secret_reader_principal_id
          principal_type             = "ServicePrincipal"
        }
      }
    }
  }
}

# Written to Key Vault like the server providers' connection strings, though it holds no credential, so that the API's
# hosting has one shape to handle: ConnectionStrings:appdb is the table endpoint, signed in to with the identity.
resource "azurerm_key_vault_secret" "appdb" {
  name         = "${var.shared_prefix}appdb-connection"
  key_vault_id = var.key_vault_id
  value        = "https://${module.storage.fqdn["table"]}/"
}

# On the platform the vault is shared, so the app is granted its own secret and nothing else.
resource "azurerm_role_assignment" "appdb_secret" {
  count = var.shared_prefix == "" ? 0 : 1

  scope                = azurerm_key_vault_secret.appdb.resource_versionless_id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = var.secret_reader_principal_id
}
