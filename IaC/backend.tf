# State lives in an Azure storage account, signed in to with Entra ID.
#
# The block is empty on purpose: nothing about who runs this is written into a scaffold. `terraform init` gets the rest:
# a preview's from the locked workflow (.github/workflows/deploy.yml), a developer's own by hand:
#
#   terraform init \
#     -backend-config="storage_account_name=<account>" -backend-config="container_name=<container>" \
#     -backend-config="key=<repository>/<environment>.tfstate" -backend-config="use_azuread_auth=true"
#
# To experiment with local state instead, create backend_override.tf (gitignored) containing
#
#   terraform {
#     backend "local" {}
#   }
#
# and run `terraform init`. Override files replace this block entirely.

terraform {
  backend "azurerm" {}
}
