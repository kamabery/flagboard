provider "azurerm" {
  features {}

  # The account refuses shared keys, so the provider's own data-plane calls sign in with Entra too.
  storage_use_azuread = true
}

provider "azapi" {}
