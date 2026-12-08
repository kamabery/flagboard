output "provider_name" {
  description = "The value the API reads as Database:Provider. It must agree with the provider the scaffold was generated with."
  value       = "none"
}

output "appdb_connection_secret_id" {
  value = azurerm_key_vault_secret.appdb.versionless_id
}

output "appdb_connection_secret_name" {
  value = azurerm_key_vault_secret.appdb.name
}

# No event store: the events slice takes a SQL provider (aspire-addon add pairs one with each).
output "eventstore_connection_secret_id" {
  value = null
}

output "eventstore_connection_secret_name" {
  value = null
}

output "volumes" {
  value = []
}

output "volume_mounts" {
  value = []
}

output "single_writer" {
  value = false
}

output "server_name" {
  description = "Null: a table has no server."
  value       = null
}

output "storage_account_name" {
  description = "Where the Apps table lives."
  value       = module.storage.name
}

output "role_name" {
  description = "Null: only a preview on the shared Postgres server has a login of its own."
  value       = null
}

output "database_names" {
  value = null
}

output "server_resource_group" {
  value = null
}

output "server_fqdn" {
  value = null
}
