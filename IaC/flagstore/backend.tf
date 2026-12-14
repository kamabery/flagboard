# State lives in the factory's Terraform state account (ai-factory, factory/infra/tfstate), container `roots`, opened with
# your own `az login`: only the account's admin can. See README.md.
# terraform init -backend-config="storage_account_name=<account>"
terraform {
  backend "azurerm" {
    container_name   = "roots"
    key              = "flagstore.tfstate"
    use_azuread_auth = true
  }
}
