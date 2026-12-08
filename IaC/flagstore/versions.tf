# The flag store root (spec 28 step 5e), applied by hand once, apart from the app's own root in IaC/.

terraform {
  required_version = ">= 1.9.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.14"
    }

    # Tables through the control plane: the account refuses shared keys, and a data-plane create would need a role
    # the applying identity may not have yet.
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.12"
    }

    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }
}
