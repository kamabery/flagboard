# HCP sets this itself when dynamic credentials are on. Null outside HCP: a developer's own
# `az login`, or an offline `terraform test`.
#
# The factory's variable set carries more than one configuration, and then HCP no longer configures
# the providers: each one must say use_oidc and read its token and client id from these paths. Without
# that, azurerm falls back to the Azure CLI, which HCP's runners do not have (as flagboard's own IaC/).
variable "tfc_azure_dynamic_credentials" {
  description = "Set by HCP Terraform. Do not set by hand."
  type = object({
    default = object({ client_id_file_path = string, oidc_token_file_path = string })
    aliases = map(object({ client_id_file_path = string, oidc_token_file_path = string }))
  })
  default = null
}

locals {
  hcp_credentials = try(var.tfc_azure_dynamic_credentials.default, null)
}

provider "azurerm" {
  features {}

  # The account refuses shared keys, so the provider's own data-plane calls sign in with Entra too.
  storage_use_azuread = true

  use_oidc             = local.hcp_credentials != null
  use_cli              = local.hcp_credentials == null
  client_id_file_path  = try(local.hcp_credentials.client_id_file_path, null)
  oidc_token_file_path = try(local.hcp_credentials.oidc_token_file_path, null)
}

provider "azapi" {
  use_oidc             = local.hcp_credentials != null
  use_cli              = local.hcp_credentials == null
  client_id_file_path  = try(local.hcp_credentials.client_id_file_path, null)
  oidc_token_file_path = try(local.hcp_credentials.oidc_token_file_path, null)
}
