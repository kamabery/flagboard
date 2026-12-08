# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# Hosting (spec appservice-free-hosting): containerapps, the default, plans what it always has. appservice-free puts the
# API - and the UI it serves from wwwroot - on one Linux F1 plan and web app per environment, a j<NNN> preview
# included, and plans no Container Apps, registry or Static Web App.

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

# Computed values a mock leaves unknown at plan.
override_resource {
  target          = azurerm_user_assigned_identity.app
  override_during = plan
  values = {
    id        = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-shelf-j012"
    client_id = "22222222-2222-2222-2222-222222222222"
  }
}

override_resource {
  target          = random_string.suffix
  override_during = plan
  values = {
    result = "abcde"
  }
}

override_resource {
  target          = azurerm_service_plan.api
  override_during = plan
  values = {
    id = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.Web/serverFarms/asp-shelf-j012"
  }
}

override_resource {
  target          = azurerm_linux_web_app.api
  override_during = plan
  values = {
    default_hostname = "app-shelf-j012-abcde.azurewebsites.net"
  }
}

# Whichever data store module shipped: these runs are about hosting, so the store is held fixed and they plan the same
# in every scaffold (tests/database-none.tftest.hcl covers the none module itself).
override_module {
  target = module.database
  outputs = {
    provider_name                     = "none"
    appdb_connection_secret_id        = "https://kv-shelf-j012-abcde.vault.azure.net/secrets/appdb-connection"
    appdb_connection_secret_name      = "appdb-connection"
    eventstore_connection_secret_id   = "https://kv-shelf-j012-abcde.vault.azure.net/secrets/eventstore-connection"
    eventstore_connection_secret_name = "eventstore-connection"
    volumes                           = []
    volume_mounts                     = []
    single_writer                     = false
    server_name                       = null
    server_resource_group             = null
    server_fqdn                       = null
    storage_account_name              = "stshelfj012abcde"
    role_name                         = null
    database_names                    = null
  }
}

variables {
  # The hosting these runs assume; a run that tests App Service F1 sets its own. Named here so a scaffold whose
  # envs say appservice-free (factory scaffold-hosting) still passes `terraform test -var-file=envs/<env>.tfvars`.
  hosting = "containerapps"

  project_name = "shelf"
  environment  = "j012"
  location     = "westus2"

  include_events = false

  entra_external_tenant_id    = "00000000-0000-0000-0000-000000000000"
  entra_external_subdomain    = "shelfqa"
  entra_external_user_flow_id = "00000000-0000-0000-0000-000000000000"
}

run "container_apps_is_the_default" {
  command = plan

  variables {
    location       = "centralus"
    include_events = true
  }

  assert {
    condition     = length(azurerm_container_app.api) == 1 && length(azurerm_container_registry.main) == 1 && length(azurerm_container_app_environment.main) == 1
    error_message = "With no hosting set, the API is a container app in its own environment, pulling from the registry."
  }

  assert {
    condition     = length(azurerm_service_plan.api) == 0 && length(azurerm_linux_web_app.api) == 0
    error_message = "Container Apps hosting plans no App Service."
  }

  assert {
    condition     = output.web_app_name == null
    error_message = "There is no web app to deploy to."
  }
}

run "appservice_free_is_one_f1_plan_and_app_for_the_preview" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = azurerm_service_plan.api[0].sku_name == "F1" && azurerm_service_plan.api[0].os_type == "Linux"
    error_message = "appservice-free is a Linux F1 plan."
  }

  assert {
    condition     = azurerm_service_plan.api[0].name == "asp-shelf-j012" && azurerm_service_plan.api[0].location == "westus2"
    error_message = "Each environment, a preview included, gets a plan of its own (Kurt, 2026-12-05), in its own region."
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].service_plan_id == azurerm_service_plan.api[0].id && azurerm_linux_web_app.api[0].https_only
    error_message = "The web app runs on that plan, HTTPS only."
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].site_config[0].always_on == false && azurerm_linux_web_app.api[0].site_config[0].application_stack[0].dotnet_version == "10.0"
    error_message = "F1 has no always-on, and the API is deployed as code on the .NET 10 stack, not as a container."
  }
}

run "appservice_free_plans_no_container_apps_registry_or_static_web_app" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = length(azurerm_container_app.api) == 0 && length(azurerm_container_app_environment.main) == 0
    error_message = "appservice-free plans no Container Apps."
  }

  assert {
    condition     = length(azurerm_container_registry.main) == 0 && length(azurerm_role_assignment.acr_pull) == 0
    error_message = "Code deploy needs no registry, which F1's budget would otherwise pay for."
  }

  assert {
    condition     = output.acr_name == null && output.acr_login_server == null
    error_message = "With no registry the registry outputs are null."
  }
}

run "the_web_app_runs_as_the_app_identity" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].identity[0].type == "UserAssigned" && contains(azurerm_linux_web_app.api[0].identity[0].identity_ids, azurerm_user_assigned_identity.app.id)
    error_message = "The web app carries the one user-assigned identity every workload uses (identity.tf)."
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].key_vault_reference_identity_id == azurerm_user_assigned_identity.app.id
    error_message = "Key Vault references resolve with that identity; App Service would otherwise try a system-assigned one."
  }
}

run "the_web_app_gets_the_api_settings" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].app_settings["ASPNETCORE_ENVIRONMENT"] == "Production"
    error_message = "The API runs as Production, as it does on Container Apps."
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].app_settings["Database__Provider"] == module.database.provider_name
    error_message = "Database:Provider comes from the data store module."
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].app_settings["ConnectionStrings__appdb"] == "@Microsoft.KeyVault(SecretUri=https://kv-shelf-j012-abcde.vault.azure.net/secrets/appdb-connection)"
    error_message = "The connection string is a Key Vault reference, so its value never enters state as an app setting."
  }

  assert {
    condition     = contains(keys(azurerm_linux_web_app.api[0].app_settings), "APPLICATIONINSIGHTS_CONNECTION_STRING")
    error_message = "servicedefaults exports telemetry only when APPLICATIONINSIGHTS_CONNECTION_STRING is set."
  }
}

run "the_api_url_is_the_web_app" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = output.api_url == "https://app-shelf-j012-abcde.azurewebsites.net"
    error_message = "The deploy reads api_url; under appservice-free it is the web app's address."
  }

  assert {
    condition     = output.api_docs_url == "https://app-shelf-j012-abcde.azurewebsites.net/api-docs"
    error_message = "Swagger is on the web app too."
  }

  assert {
    condition     = output.web_app_name == "app-shelf-j012-abcde"
    error_message = "deploy.yml zips the API onto the web app by this name."
  }
}

run "appservice_free_reads_the_flag_table_as_the_app_identity" {
  command = plan

  variables {
    hosting = "appservice-free"
    flags_table = {
      storage_account_id = "/subscriptions/s/resourceGroups/rg-factory-flags/providers/Microsoft.Storage/storageAccounts/stfactoryflags"
      name               = "flags"
    }
  }

  assert {
    condition     = azurerm_linux_web_app.api[0].app_settings["Flags__Environment"] == "preview" && azurerm_linux_web_app.api[0].app_settings["AZURE_CLIENT_ID"] == "22222222-2222-2222-2222-222222222222"
    error_message = "The web app gets the flag store's settings, and the client id DefaultAzureCredential needs."
  }
}

run "appservice_free_refuses_the_events_slice" {
  command = plan

  variables {
    hosting        = "appservice-free"
    include_events = true
  }

  expect_failures = [terraform_data.appservice_scope]
}

run "appservice_free_refuses_sqlite" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  override_module {
    target = module.database
    outputs = {
      provider_name                = "sqlite"
      appdb_connection_secret_id   = "https://kv-shelf-j012-abcde.vault.azure.net/secrets/appdb-connection"
      appdb_connection_secret_name = "appdb-connection"
      volumes                      = []
      volume_mounts                = []
      single_writer                = true
    }
  }

  expect_failures = [terraform_data.appservice_scope]
}

run "hosting_is_one_of_two" {
  command = plan

  variables {
    hosting = "appservice"
  }

  expect_failures = [var.hosting]
}
