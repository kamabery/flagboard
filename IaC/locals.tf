locals {
  # Azure name rules differ per service and none of them accept everything a project name might
  # contain. Strip to lowercase alphanumerics once, here, and derive every name from that.
  base_name  = lower(replace(var.project_name, "/[^A-Za-z0-9]/", ""))
  short_name = substr(local.base_name, 0, 14)
  suffix     = random_string.suffix.result

  resource_group_name = "rg-${local.base_name}-${var.environment}"

  # 5-50 chars, alphanumeric only - no hyphens.
  registry_name = substr("cr${local.short_name}${var.environment}${local.suffix}", 0, 50)

  # 3-24 chars, alphanumerics and hyphens, must start with a letter.
  key_vault_name = substr("kv-${local.short_name}-${var.environment}-${local.suffix}", 0, 24)

  # A j<NNN> preview in the platform's region runs on the factory's shared platform, because its
  # Container Apps environment, Postgres server and vault are what make a preview slow (setup-platform.ps1
  # in the factory, "On the platform" in README.md). dev, staging and a subscription with no platform
  # keep their own.
  on_platform = var.platform != null && var.use_platform && can(regex("^j[0-9]+$", var.environment)) && try(var.platform.location == var.location, false)

  # appservice-free (appservice.tf): the API is a web app, and nothing here makes a Container Apps environment,
  # container app, registry or Static Web App.
  on_appservice = var.hosting == "appservice-free"

  # What is unique within the shared environment, vault and server carries the preview's id.
  shared_prefix = local.on_platform ? "${local.short_name}-${var.environment}-" : ""

  container_app_environment_id     = local.on_platform ? var.platform.environment_id : one(azurerm_container_app_environment.main[*].id)
  container_app_environment_name   = local.on_platform ? var.platform.environment_name : one(azurerm_container_app_environment.main[*].name)
  container_app_environment_domain = local.on_platform ? var.platform.environment_domain : one(azurerm_container_app_environment.main[*].default_domain)
  log_analytics_workspace_id       = local.on_platform ? var.platform.log_analytics_workspace_id : azurerm_log_analytics_workspace.main[0].id
  key_vault_id                     = local.on_platform ? var.platform.key_vault_id : azurerm_key_vault.main[0].id
  key_vault_output_name            = local.on_platform ? var.platform.key_vault_name : azurerm_key_vault.main[0].name

  own_environment_name = "cae-${local.base_name}-${var.environment}"
  api_app_name         = local.on_platform ? "ca-${local.short_name}-${var.environment}-api" : "ca-${local.base_name}-api"
  events_app_name      = local.on_platform ? "ca-${local.short_name}-${var.environment}-events" : "ca-${local.base_name}-events"

  # Container Apps in one environment resolve each other on the environment's own internal domain,
  # and that name is derived from the app name rather than from the events resource. That matters:
  # the events app is declared in an add-on file (containerapp.events.tf) that a scaffold without
  # the events slice does not have, so containerapp.api.tf cannot reference it. Computing the URL
  # keeps the seam
  # open in every scaffold and costs nothing in the ones without an events service - the API simply
  # never calls it.
  events_internal_url = local.on_appservice ? null : "https://${local.events_app_name}.internal.${local.container_app_environment_domain}"

  # The API's public address, whichever way it is hosted. The front-end files read it rather than the resource.
  api_url = local.on_appservice ? "https://${azurerm_linux_web_app.api[0].default_hostname}" : "https://${azurerm_container_app.api[0].ingress[0].fqdn}"

  # The first apply happens before any image has been built, so there is nothing in the registry to
  # pull. Rather than make that a documented failure, run a public placeholder until a tag is
  # supplied. The deploy workflow always supplies one.
  placeholder_image = "mcr.microsoft.com/k8se/quickstart:latest"
  use_placeholder   = var.image_tag == null

  registry_login_server = one(azurerm_container_registry.main[*].login_server)

  # No registry (appservice-free) means no image: the interpolation would fail on null.
  api_image = (local.use_placeholder || local.registry_login_server == null) ? local.placeholder_image : "${local.registry_login_server}/${local.base_name}-api:${var.image_tag}"
  api_port  = local.use_placeholder ? 80 : 8080

  # /alive: the self check only, mapped in every environment by MapDefaultEndpoints(). NOT /health,
  # which includes the database check, so a probe on it restarts a healthy container whenever the
  # database blips. NOT /openapi/v1.json, which is traced, so a probe every 10 s floods Transactions.
  api_probe_path = local.use_placeholder ? "/" : "/alive"

  # Declared here rather than in containerapp.events.tf so that the events add-on file is nothing
  # but resources. Unused - and harmless - in a scaffold with no events slice.
  events_image = (local.use_placeholder || local.registry_login_server == null) ? local.placeholder_image : "${local.registry_login_server}/${local.base_name}-events:${var.image_tag}"

  tags = merge({
    project     = var.project_name
    environment = var.environment
    managed_by  = "terraform"
  }, var.tags)
}
