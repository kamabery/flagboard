# Things no tfvars file, workflow input or typo may plan.
#
# This file belongs to the pack: `aspire-addon infra adopt` overwrites it, so a scaffold made before
# a guard existed gets it without anyone editing its own variables.tf. That is why these are
# preconditions here rather than validations on the variables themselves.

# Production is out of scope unless a human opts in: environments are dev, staging and j<NNN> previews. A project
# that does run production applies it by hand from envs/prod.tfvars, which says environment = "prod" and
# production = true. The workflow (j<NNN> only) and the factory never pass it. Declared here, not in variables.tf,
# so `infra adopt` brings the variable and its guard together.
variable "production" {
  description = "True only in a hand-applied envs/prod.tfvars: lets environment = \"prod\" plan. Nothing automated sets it."
  type        = bool
  default     = false
}

resource "terraform_data" "no_production" {
  lifecycle {
    precondition {
      condition     = var.production || !contains(["prod", "production", "prd"], var.environment)
      error_message = "Production is not deployed from here: only a hand-applied envs/prod.tfvars with production = true plans it."
    }
    precondition {
      condition     = !var.production || var.environment == "prod"
      error_message = "production = true is only for environment = \"prod\"."
    }
  }
}

# appservice-free hosts the API alone (appservice.tf). The events service and its consumer need Container Apps, and the
# sqlite module mounts its file into a Container Apps environment that is not there.
resource "terraform_data" "appservice_scope" {
  count = local.on_appservice ? 1 : 0

  lifecycle {
    precondition {
      condition     = !var.include_events
      error_message = "hosting = \"appservice-free\" hosts the API alone; the events slice needs Container Apps."
    }

    precondition {
      condition     = module.database.provider_name != "sqlite"
      error_message = "hosting = \"appservice-free\" takes dbProvider none, postgres or sqlserver; sqlite's file share mounts into Container Apps."
    }
  }
}
