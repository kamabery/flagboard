# flagboard's permanent home (ai-factory roadmap spec 28, F3/F16). Applied by hand, never by the factory or the
# workflow (guards.tf: production = true is what lets environment = "prod" plan). State is its own:
#
#   terraform -chdir=IaC init -backend-config="storage_account_name=<the factory's state account>" \
#     -backend-config="container_name=roots" -backend-config="key=flagboard/prod.tfstate" \
#     -backend-config="use_azuread_auth=true"
#   terraform -chdir=IaC apply -var-file=envs/prod.tfvars
project_name = "flagboard"
environment  = "prod"
production   = true

# App Service F1: F1 quota is zero in centralus, eastus and eastus2.
location = "westus2"
hosting  = "appservice-free"

api_min_replicas = 0
api_max_replicas = 2

include_events       = false
cors_allowed_origins = []

# Sign-in: the previews' External tenant (Kurt's call, 2026-12-14). Kurt is the only user.
entra_external_tenant_id    = "b9423072-52e3-464e-bacf-fc71b75defbc"
entra_external_subdomain    = "kamfactorypv"
entra_external_user_flow_id = "173cb019-685c-44dd-b747-771d254e0647"

# The shared flag store (IaC/flagstore). Prod reads and toggles the prod rows; its identity gets Table Data
# Contributor on the account (flags.tf).
flags_table = {
  storage_account_id = "/subscriptions/168ea8ac-e788-469b-926d-7a09731ab37c/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflags0a5sdp"
  name               = "flagboard"
}

# Only Kurt toggles (F14, F16): kurt.a.mabery@outlook.com, a local account in the External tenant. No QA user role in prod.
auth_app_roles = {
  FlagAdmin = { description = "Toggles flags.", members = ["a59bb94e-227f-4d83-b001-d6dcb688d2a4"], qa_user = false }
}
