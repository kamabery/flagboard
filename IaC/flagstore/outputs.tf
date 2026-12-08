output "flags_table" {
  description = "Each app's flags_table value, for that app's IaC/envs/*.tfvars."
  value = {
    for app in var.apps : app => {
      storage_account_id = azurerm_storage_account.flags.id
      name               = app
    }
  }
}
