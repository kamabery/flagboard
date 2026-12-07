# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# dbProvider none (spec appservice-free-hosting): no SQL database. The Apps live in an Azure Table in a keyless
# account, read and written by the app identity. Ships only in a none scaffold, with its module.
#
# The account is the Azure Verified Module (azapi underneath): azurerm's own account resource reads the file service on
# every refresh, which a keyless account answers with 404 (spec B's live proof). A mock sees only the module's outputs,
# so what it is asked for is proven live, and these hold the wiring around it.
#
# This file sits beside the configuration, not in tests/, on purpose. terraform init installs the registry module once
# per run, into .terraform/modules/test.<file path>.<run>.storage, and from tests/ that name carries a "tests\" that
# Windows reads as a folder that does not exist: in a none scaffold, where the root installs the same module first,
# init failed on every run (spec B's live proof). From here the name is flat.

mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      subscription_id = "00000000-0000-0000-0000-000000000000"
    }
  }
}

mock_provider "azapi" {}

variables {
  resource_group_name            = "rg-shelf-j012"
  location                       = "westus2"
  name_prefix                    = "shelf"
  short_name                     = "shelf"
  environment                    = "j012"
  suffix                         = "abcde"
  key_vault_id                   = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.KeyVault/vaults/kv-shelf-j012-abcde"
  container_app_environment_id   = null
  container_app_environment_name = null
  include_events                 = false
  secret_reader_principal_id     = "33333333-3333-3333-3333-333333333333"
  tags                           = {}
}

run "table" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  assert {
    condition     = module.storage.tables["data"].name == "apps"
    error_message = "The IaC makes the table TableAppRepository reads (TableName = \"apps\"); nothing in Azure creates it at startup."
  }

  assert {
    condition     = output.storage_account_name == "stshelfj012abcde"
    error_message = "The account is named for the environment, like the sqlite module's."
  }
}

run "endpoint" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  override_module {
    target = module.storage
    outputs = {
      name   = "stshelfj012abcde"
      fqdn   = { table = "stshelfj012abcde.table.core.windows.net" }
      tables = { data = { id = "t", name = "apps", storage_account_name = "stshelfj012abcde" } }
    }
  }

  assert {
    condition     = azurerm_key_vault_secret.appdb.value == "https://stshelfj012abcde.table.core.windows.net/"
    error_message = "ConnectionStrings:appdb holds the account's table endpoint; PersistenceConfigurator signs in to it with DefaultAzureCredential."
  }

  assert {
    condition     = output.provider_name == "none" && output.single_writer == false && length(output.volumes) == 0
    error_message = "Database:Provider is none, a table scales out, and there is nothing to mount."
  }
}

run "platform_secret" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  variables {
    shared_prefix = "shelf-j012-"
  }

  assert {
    condition     = azurerm_key_vault_secret.appdb.name == "shelf-j012-appdb-connection" && length(azurerm_role_assignment.appdb_secret) == 1
    error_message = "In the shared vault the secret carries the preview's prefix and the app reads only it."
  }
}
