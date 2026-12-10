project_name = "flagboard"
# eastus2 refused B_Standard_B1ms for the factory's subscription (SkuNotAvailable, J-019); centralus
# also offers Static Web Apps. dev and staging use it too.
location = "westus2"

# One factory job's preview. The workflow passes -var environment=j<NNN> (the job id), which names
# the resource group and the state file after it; nothing here names an environment.

# Idle previews cost nothing to keep the API warm: scale to zero, and never past one replica.
api_min_replicas = 0
api_max_replicas = 1

# Set to true when the event-sourcing slice was scaffolded, as in dev.tfvars.
include_events = false

log_retention_days = 30

# Tagged so a sweep can find a preview that outlived its job. The factory's own sweep
# destroys it after 24 hours.
tags = {
  ephemeral = "true"
}
# App Service F1 (factory scaffold-hosting): F1 quota is zero in centralus, eastus and eastus2.
hosting = "appservice-free"

# The previews' External tenant (factory/infra/previews: terraform output target_tfvars; docs/DEPLOY.md, section 3).
entra_external_tenant_id    = "b9423072-52e3-464e-bacf-fc71b75defbc"
entra_external_subdomain    = "kamfactorypv"
entra_external_user_flow_id = "173cb019-685c-44dd-b747-771d254e0647"

# The shared flag store (IaC/flagstore: terraform output flags_table). Previews read the preview rows.
flags_table = {
  storage_account_id = "/subscriptions/168ea8ac-e788-469b-926d-7a09731ab37c/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflags0a5sdp"
  name               = "flagboard"
}

# App roles (docs/PRODUCT.md): the preview's QA user may toggle flags.
auth_app_roles = {
  FlagAdmin = { description = "Toggles flags.", qa_user = true }
}
