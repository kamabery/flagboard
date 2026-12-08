# Sign-in, in Azure: Entra External ID standing in for the Keycloak the AppHost runs locally.
#
# The API and both front ends do not know which provider they talk to. They read Auth:* - the API
# from its environment (the env blocks this add-on inserts into containerapp.api.tf), the front
# ends from the API's GET /auth/config. So the whole difference between local and Azure is here.
#
# Per environment (dev, staging, each j<NNN> preview) this creates, in the External tenant:
#   - one app registration: a public SPA client whose redirect URIs are the front end's, which also
#     exposes the "access" scope its own access tokens are issued for (aud = its client id), and the
#     app roles auth_app_roles declares, assigned to their members (and the QA user where opted in)
#   - its link to the tenant's sign-in user flow
#   - one QA user (email + generated password), the password kept in this environment's Key Vault
# All of it is destroyed with the environment.
#
# Made once, by hand (see RESOURCE-MAP.md):
#   - the External tenant itself, and a sign-in user flow in it (Terraform cannot create a tenant)
#   - an app registration there that HCP signs in as, with Application.ReadWrite.All,
#     User.ReadWrite.All and EventListener.ReadWrite.All, and a federated credential for HCP
#   - TFC_AZURE_PROVIDER_AUTH_EXTERNAL / TFC_AZURE_RUN_CLIENT_ID_EXTERNAL on the variable set, which
#     is what makes HCP hand this configuration the "EXTERNAL" credentials below
#   - the entra_external_* ids below, in IaC/envs/<environment>.tfvars: not secrets, and one source

variable "entra_external_tenant_id" {
  description = "The Entra External ID tenant's id."
  type        = string
  default     = null
}

variable "entra_external_subdomain" {
  description = "The tenant's subdomain - the <name> in <name>.onmicrosoft.com and <name>.ciamlogin.com."
  type        = string
  default     = null
}

variable "entra_external_user_flow_id" {
  description = "Id of the sign-in user flow (an authenticationEventsFlow) each environment's app is added to."
  type        = string
  default     = null
}

variable "auth_admin_email" {
  description = "The admin's email, for an app that has an admin: it reaches the API as Auth:AdminEmail. Null sets nothing."
  type        = string
  default     = null
}

variable "auth_app_roles" {
  description = <<-EOT
    App roles (specs/app-roles.md), per environment: name => { description, members, qa_user }. The name is the role a
    token carries in its roles claim and [RequireRole("<name>")] checks. members are External tenant user object ids;
    qa_user = true also gives the role to this environment's QA user (a preview's tests act as it; leave it false in
    prod). Empty declares no roles.
  EOT
  type = map(object({
    description = string
    members     = optional(list(string), [])
    qa_user     = optional(bool, false)
  }))
  default = {}

  validation {
    condition     = alltrue([for name in keys(var.auth_app_roles) : can(regex("^[A-Za-z][A-Za-z0-9._-]*$", name))])
    error_message = "An app role name starts with a letter and has only letters, digits, '.', '_' and '-' (it is a token claim value)."
  }
}

# var.tfc_azure_dynamic_credentials is declared in providers.tf.
locals {
  external_credentials = try(var.tfc_azure_dynamic_credentials.aliases["EXTERNAL"], null)

  auth_authority = "https://${coalesce(var.entra_external_subdomain, "unset")}.ciamlogin.com/${coalesce(var.entra_external_tenant_id, "unset")}/v2.0"
  auth_client_id = azuread_application.spa.client_id
  auth_scope     = "openid profile offline_access ${azuread_application.spa.client_id}/access"

  graph_app_id = "00000003-0000-0000-c000-000000000000"

  # Auth:* as App Service app settings: the add-on's wiring merges this into appservice.tf, as it adds the same values
  # to the container's env in containerapp.api.tf.
  auth_app_settings = merge(
    {
      Auth__Authority = local.auth_authority
      Auth__Audience  = local.auth_client_id
      Auth__ClientId  = local.auth_client_id
      Auth__Scope     = local.auth_scope
    },
    var.auth_admin_email == null ? {} : { Auth__AdminEmail = var.auth_admin_email },
  )

  # One assignment per role and member, keyed "<role>/<object id>".
  auth_role_members = merge([
    for role, r in var.auth_app_roles : { for m in r.members : "${role}/${m}" => { role = role, principal = m } }
  ]...)
}

provider "azuread" {
  tenant_id            = var.entra_external_tenant_id
  use_oidc             = true
  client_id_file_path  = try(local.external_credentials.client_id_file_path, null)
  oidc_token_file_path = try(local.external_credentials.oidc_token_file_path, null)
}

provider "msgraph" {
  tenant_id            = var.entra_external_tenant_id
  use_oidc             = true
  client_id_file_path  = try(local.external_credentials.client_id_file_path, null)
  oidc_token_file_path = try(local.external_credentials.oidc_token_file_path, null)
}

# The External tenant is required only for an apply; an offline test plans without it.
resource "terraform_data" "entra_external_configured" {
  lifecycle {
    precondition {
      condition     = var.entra_external_tenant_id != null && var.entra_external_subdomain != null && var.entra_external_user_flow_id != null
      error_message = "Set entra_external_tenant_id, entra_external_subdomain and entra_external_user_flow_id in IaC/envs/<environment>.tfvars."
    }
  }
}

resource "random_uuid" "access_scope" {}

resource "random_uuid" "app_role" {
  for_each = var.auth_app_roles
}

data "azuread_service_principal" "graph" {
  client_id = local.graph_app_id
}

# The SPA redirect URIs are not set here: they are the front end's, and which front end this
# scaffold has is not knowable from this file. auth.redirects.<front end>.tf owns them.
resource "azuread_application" "spa" {
  display_name     = "${local.base_name}-${var.environment}"
  sign_in_audience = "AzureADMyOrg"

  api {
    requested_access_token_version = 2

    oauth2_permission_scope {
      id                         = random_uuid.access_scope.result
      value                      = "access"
      type                       = "User"
      enabled                    = true
      admin_consent_display_name = "Call the ${local.base_name} API"
      admin_consent_description  = "Call the ${local.base_name} API as the signed-in user."
      user_consent_display_name  = "Call the ${local.base_name} API"
      user_consent_description   = "Call the ${local.base_name} API as you."
    }
  }

  # Entra puts the roles a user is assigned in the access token's roles claim.
  dynamic "app_role" {
    for_each = var.auth_app_roles
    content {
      id                   = random_uuid.app_role[app_role.key].result
      value                = app_role.key
      display_name         = app_role.key
      description          = app_role.value.description
      allowed_member_types = ["User"]
      enabled              = true
    }
  }

  required_resource_access {
    resource_app_id = local.graph_app_id

    dynamic "resource_access" {
      for_each = ["openid", "profile", "offline_access"]
      content {
        id   = data.azuread_service_principal.graph.oauth2_permission_scope_ids[resource_access.value]
        type = "Scope"
      }
    }
  }

  # So an app can tell who is signing in: Entra External ID puts email in a token only as an optional claim.
  optional_claims {
    access_token {
      name = "email"
    }
    id_token {
      name = "email"
    }
  }

  # identifier_uris is owned by azuread_application_identifier_uri.spa below; without ignoring it,
  # any later update to this app clears the URI (J-022: AADSTS500011).
  lifecycle {
    ignore_changes = [single_page_application, identifier_uris]
  }

  depends_on = [terraform_data.entra_external_configured]
}

resource "azuread_application_identifier_uri" "spa" {
  application_id = azuread_application.spa.id
  identifier_uri = "api://${azuread_application.spa.client_id}"
}

resource "azuread_service_principal" "spa" {
  client_id = azuread_application.spa.client_id
}

# Consent granted here, once, so a QA user is never asked to consent to the app's own scope.
resource "azuread_service_principal_delegated_permission_grant" "graph" {
  service_principal_object_id          = azuread_service_principal.spa.object_id
  resource_service_principal_object_id = data.azuread_service_principal.graph.object_id
  claim_values                         = ["openid", "profile", "offline_access"]
}

resource "azuread_service_principal_delegated_permission_grant" "self" {
  service_principal_object_id          = azuread_service_principal.spa.object_id
  resource_service_principal_object_id = azuread_service_principal.spa.object_id
  claim_values                         = ["access"]
}

# Graph removes the app from the flow when the app is deleted, so there is nothing to undo here.
resource "msgraph_resource_action" "user_flow_link" {
  resource_url = "identity/authenticationEventsFlows/${coalesce(var.entra_external_user_flow_id, "unset")}/conditions/applications/includeApplications"
  method       = "POST"
  body = {
    "@odata.type" = "#microsoft.graph.authenticationConditionApplication"
    appId         = azuread_application.spa.client_id
  }

  # The user flow cannot see a new app until Entra replicates it, which has taken minutes: until then
  # this is a 400, "The application id ... is invalid" (AADB2C), that the provider will not retry alone.
  retry = {
    error_message_regex = ["The application id .* is invalid"]
  }

  timeouts {
    create = "20m"
  }

  depends_on = [azuread_service_principal.spa, azuread_application_identifier_uri.spa]
}

resource "azuread_app_role_assignment" "member" {
  for_each = local.auth_role_members

  app_role_id         = random_uuid.app_role[each.value.role].result
  principal_object_id = each.value.principal
  resource_object_id  = azuread_service_principal.spa.object_id
}

# Opt-in per role (qa_user): a preview's QA user can then exercise the role's endpoints.
resource "azuread_app_role_assignment" "qa" {
  for_each = toset([for role, r in var.auth_app_roles : role if r.qa_user])

  app_role_id         = random_uuid.app_role[each.key].result
  principal_object_id = msgraph_resource.qa_user.id
  resource_object_id  = azuread_service_principal.spa.object_id
}

resource "random_password" "qa" {
  length  = 24
  special = true
}

# A local account that signs in with email and password through the user flow. azuread_user cannot
# express that identity, which is why this one resource talks to Graph directly.
resource "msgraph_resource" "qa_user" {
  url = "users"
  body = {
    accountEnabled   = true
    displayName      = "QA ${var.environment}"
    passwordPolicies = "DisablePasswordExpiration"
    passwordProfile = {
      forceChangePasswordNextSignIn = false
      password                      = random_password.qa.result
    }
    identities = [{
      signInType       = "emailAddress"
      issuer           = "${coalesce(var.entra_external_subdomain, "unset")}.onmicrosoft.com"
      issuerAssignedId = "qa-${var.environment}@${local.base_name}.test"
    }]
  }

  depends_on = [terraform_data.entra_external_configured]
}

resource "azurerm_key_vault_secret" "qa_password" {
  name         = "${local.shared_prefix}qa-password"
  value        = random_password.qa.result
  key_vault_id = local.key_vault_id

  depends_on = [azurerm_role_assignment.kv_secrets_officer]
}

output "auth_authority" {
  value = local.auth_authority
}

output "qa_user" {
  description = "Sign in as this on the front end. The password is qa_password, and Key Vault's qa-password."
  value       = "qa-${var.environment}@${local.base_name}.test"
}

output "qa_password" {
  value     = random_password.qa.result
  sensitive = true
}
