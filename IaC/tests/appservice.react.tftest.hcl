# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# The React add-on under appservice-free (spec appservice-free-hosting): the API serves the built UI from its wwwroot on
# the one web app, so there is no Static Web App, no linked backend, and react_url is the web app's address.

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

run "container_apps_keeps_the_static_web_app" {
  command = plan

  variables {
    location       = "centralus"
    include_events = true
  }

  assert {
    condition     = length(azurerm_static_web_app.react) == 1 && length(azapi_resource.react_linked_backend) == 1
    error_message = "With no hosting set, React is a Static Web App with the API as its linked backend."
  }
}

run "appservice_free_serves_react_from_the_web_app" {
  command = plan

  variables {
    hosting = "appservice-free"
  }

  assert {
    condition     = length(azurerm_static_web_app.react) == 0 && length(azapi_resource.react_linked_backend) == 0
    error_message = "The API serves the UI on the same origin: no Static Web App, which would cost Standard's fee for its linked backend."
  }

  assert {
    condition     = output.react_url == output.api_url && output.react_api_key == null
    error_message = "The deploy and the factory's smoke read react_url; it is the web app, and there is no deployment token."
  }
}
