# None under appservice-free: the API is deployed as code there (appservice.tf).
resource "azurerm_container_registry" "main" {
  count = local.on_appservice ? 0 : 1

  name                = local.registry_name
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "Basic"

  # No admin user. The container apps pull with the managed identity below, and the pipeline pushes
  # with its own federated credential - neither needs a shared password.
  admin_enabled = false

  tags = local.tags
}

resource "azurerm_role_assignment" "acr_pull" {
  count = local.on_appservice ? 0 : 1

  scope                = azurerm_container_registry.main[0].id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}
