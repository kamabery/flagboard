# No provider says how it signs in: each reads ARM_* from the environment, which the locked workflow sets
# (ARM_USE_OIDC and friends), and otherwise uses a developer's own `az login`.

locals {
  # Azure adds a "Failure Anomalies" alert rule to Application Insights minutes after it is
  # created, outside the state, and azurerm will not delete a resource group that still holds
  # anything - so every preview that lived that long failed its destroy (canary-8). A j<NNN> preview
  # is disposable by definition; dev and staging keep the guard.
  delete_unmanaged_resources = can(regex("^j[0-9]+$", var.environment))

  # A destroyed Log Analytics workspace is only soft-deleted for 14 days, and the next apply of the
  # same name recovers it. The factory's canary reapplies j000 every run, and canaries minutes apart
  # on a recovered workspace got no telemetry at all (factory canaries 44 and 46). A j<NNN> preview's
  # destroy deletes it for good; dev and staging keep it recoverable.
  permanently_delete_workspace = local.delete_unmanaged_resources
}

provider "azurerm" {
  features {
    resource_group {
      prevent_deletion_if_contains_resources = !local.delete_unmanaged_resources
    }
    log_analytics_workspace {
      permanently_delete_on_destroy = local.permanently_delete_workspace
    }
  }

  # azurerm 4.x requires a subscription. Leave the variable null and it falls back to
  # ARM_SUBSCRIPTION_ID, or to whatever `az account show` reports - which is what a developer
  # running this by hand will want.
  subscription_id = var.subscription_id
}

provider "azapi" {}
