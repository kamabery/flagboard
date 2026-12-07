# The API on App Service F1 (Linux), when hosting = "appservice-free" (README.md, "Hosting on App Service F1").
# Free, for one small app that tolerates cold starts: F1 has no
# always-on, 60 CPU-minutes a day and 1 GB, and the first request after idle takes 35-45 s.
#
# One plan and one web app per environment, a j<NNN> preview included (Kurt, 2026-12-05): F1 plans are free, and a
# shared plan would share its daily CPU budget. The API is deployed as code (a zip of `dotnet publish`), so there is
# no registry, and it serves the built UI from its own wwwroot, so there is no Static Web App and no CORS.
#
# F1 quota is per region and is zero in most of this subscription's: it was granted in westus2, which is why a
# scaffold that picks this hosting sets location = "westus2" beside it.

resource "azurerm_service_plan" "api" {
  count = local.on_appservice ? 1 : 0

  name                = "asp-${local.base_name}-${var.environment}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  os_type             = "Linux"
  sku_name            = "F1"
  tags                = local.tags
}

resource "azurerm_linux_web_app" "api" {
  count = local.on_appservice ? 1 : 0

  # Global (it is the azurewebsites.net host name), so it carries the suffix the registry and vault carry.
  name                = "app-${local.base_name}-${var.environment}-${local.suffix}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  service_plan_id     = azurerm_service_plan.api[0].id
  https_only          = true
  tags                = local.tags

  # The one identity every workload uses (identity.tf), which already holds its roles before the app exists. Key
  # Vault references resolve with it too; without key_vault_reference_identity_id App Service tries a system-assigned
  # identity this app does not have.
  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  key_vault_reference_identity_id = azurerm_user_assigned_identity.app.id

  site_config {
    # F1 cannot keep the app warm.
    always_on  = false
    ftps_state = "Disabled"

    application_stack {
      dotnet_version = "10.0"
    }
  }

  # The settings containerapp.api.tf gives the container, as app settings. ConnectionStrings__appdb is a Key Vault
  # reference, so the value never enters this configuration or its state.
  app_settings = merge(
    local.api_identity_settings,
    local.flags_settings,
    # <<addon-api-settings>> - scaffolding inserts add-on app settings maps below this line.

    local.auth_app_settings,
    {
      ASPNETCORE_ENVIRONMENT                = "Production"
      Database__Provider                    = module.database.provider_name
      ConnectionStrings__appdb              = "@Microsoft.KeyVault(SecretUri=${module.database.appdb_connection_secret_id})"
      APPLICATIONINSIGHTS_CONNECTION_STRING = azurerm_application_insights.main.connection_string
    },
  )

  # The vault grant must land before the first start resolves the reference (on the platform the module grants the
  # app its own secret instead).
  depends_on = [azurerm_role_assignment.kv_secrets_user]
}
