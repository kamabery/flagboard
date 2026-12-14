# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# Feature flags (docs/FLAGS.md): with no flags_table the API serves flags.json's defaults and Terraform adds nothing;
# with one, the app identity may read and write the flag store account (every app's table and audit table, and the
# list of tables; J-053's toggle writes a flag row and its audit row), and the API is told where its own table is and which environment's rows are its own
# (every j<NNN> preview reads "preview").

mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id = "00000000-0000-0000-0000-000000000000"
      object_id = "00000000-0000-0000-0000-000000000000"
    }
  }
}

mock_provider "azapi" {}

mock_provider "azuread" {
  mock_data "azuread_service_principal" {
    defaults = {
      object_id = "00000000-0000-0000-0000-000000000000"
      oauth2_permission_scope_ids = {
        openid         = "00000000-0000-0000-0000-000000000001"
        profile        = "00000000-0000-0000-0000-000000000002"
        offline_access = "00000000-0000-0000-0000-000000000003"
      }
    }
  }
}

mock_provider "msgraph" {}

# Ids are computed, so a mock leaves them unknown at plan. These pin them, in the portal's mixed case.
override_resource {
  target          = azurerm_application_insights.main
  override_during = plan
  values = {
    id     = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.Insights/components/appi-shelf-j012"
    app_id = "11111111-1111-1111-1111-111111111111"
  }
}

override_resource {
  target          = azurerm_application_insights_workbook.main
  override_during = plan
  values = {
    id = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.Insights/workbooks/0c4f26b6-231b-5a69-939f-bfedfc95573f"
  }
}

variables {
  # The hosting these runs assume; a run that tests App Service F1 sets its own. Named here so a scaffold whose
  # envs say appservice-free (factory scaffold-hosting) still passes `terraform test -var-file=envs/<env>.tfvars`.
  hosting = "containerapps"

  project_name = "shelf"
  environment  = "j012"
  location     = "centralus"

  include_events = true

  entra_external_tenant_id    = "00000000-0000-0000-0000-000000000000"
  entra_external_subdomain    = "shelfqa"
  entra_external_user_flow_id = "00000000-0000-0000-0000-000000000000"

  platform = {
    location                   = "centralus"
    environment_id             = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.App/managedEnvironments/cae-factory-platform"
    environment_name           = "cae-factory-platform"
    environment_domain         = "calm.centralus.azurecontainerapps.io"
    log_analytics_workspace_id = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.OperationalInsights/workspaces/log-factory-platform"
    key_vault_id               = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.KeyVault/vaults/kv-factory-abc"
    key_vault_name             = "kv-factory-abc"
    postgres_server_id         = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.DBforPostgreSQL/flexibleServers/psql-factory-abc"
    postgres_server_name       = "psql-factory-abc"
    postgres_server_fqdn       = "psql-factory-abc.postgres.database.azure.com"
    postgres_resource_group    = "rg-factory-platform"
  }
}

run "no_flag_store_by_default" {
  command = plan

  # Explicit, so a var-file that names the store (envs/ephemeral.tfvars) does not set it here.
  variables {
    flags_table = null
  }

  assert {
    condition     = length(azurerm_role_assignment.flags_reader) == 0
    error_message = "With no flags_table there is nothing to read, so no role assignment."
  }
  assert {
    condition     = length([for e in azurerm_container_app.api[0].template[0].container[0].env : e if startswith(e.name, "Flags__")]) == 0
    error_message = "With no flags_table the API gets no Flags__ settings and serves flags.json's defaults."
  }
}

run "a_preview_reads_the_preview_rows_of_the_flag_table" {
  command = plan

  # The API identity's principal id, pinned so the grant's principal can be checked at plan.
  override_resource {
    target          = azurerm_user_assigned_identity.app
    override_during = plan
    values = {
      id           = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-shelf-j012"
      client_id    = "22222222-2222-2222-2222-222222222222"
      principal_id = "33333333-3333-3333-3333-333333333333"
    }
  }

  variables {
    flags_table = {
      storage_account_id = "/subscriptions/s/resourceGroups/rg-shelf-flags/providers/Microsoft.Storage/storageAccounts/stshelfflags"
      name               = "flags"
    }
  }

  assert {
    condition     = length(azurerm_role_assignment.flags_reader) == 1
    error_message = "The app identity needs one role assignment to read the flag table."
  }
  assert {
    condition     = azurerm_role_assignment.flags_reader[0].role_definition_name == "Storage Table Data Contributor"
    error_message = "Contributor (J-053): the API toggles flags and writes each app's audit rows; Contributor still lists and reads."
  }
  assert {
    condition     = azurerm_role_assignment.flags_reader[0].scope == "/subscriptions/s/resourceGroups/rg-shelf-flags/providers/Microsoft.Storage/storageAccounts/stshelfflags"
    error_message = "Scoped to the flag store account itself, so the API can list the tables and read every app's table and audit table."
  }
  assert {
    condition     = azurerm_role_assignment.flags_reader[0].principal_id == "33333333-3333-3333-3333-333333333333"
    error_message = "The grant is the API identity's, and nobody else's."
  }
  assert {
    condition = { for e in azurerm_container_app.api[0].template[0].container[0].env : e.name => e.value if startswith(e.name, "Flags__") } == {
      Flags__TableEndpoint = "https://stshelfflags.table.core.windows.net/"
      Flags__TableName     = "flags"
      Flags__Environment   = "preview"
    }
    error_message = "The API needs the table's endpoint and name, and reads the preview rows in a j<NNN> preview."
  }
  assert {
    condition     = contains([for e in azurerm_container_app.api[0].template[0].container[0].env : e.name], "AZURE_CLIENT_ID")
    error_message = "DefaultAzureCredential needs AZURE_CLIENT_ID to use the user-assigned identity."
  }
}

run "dev_reads_the_dev_rows" {
  command = plan

  variables {
    environment = "dev"
    flags_table = {
      storage_account_id = "/subscriptions/s/resourceGroups/rg-shelf-flags/providers/Microsoft.Storage/storageAccounts/stshelfflags"
      name               = "flags"
    }
  }

  assert {
    condition     = one([for e in azurerm_container_app.api[0].template[0].container[0].env : e.value if e.name == "Flags__Environment"]) == "dev"
    error_message = "dev, staging and prod read their own rows."
  }
}

run "a_flag_table_needs_a_storage_account_id" {
  command = plan

  variables {
    flags_table = {
      storage_account_id = "stshelfflags"
      name               = "flags"
    }
  }

  expect_failures = [var.flags_table]
}
