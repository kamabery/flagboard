# State lives in HCP Terraform, in flagboard's project, as the workspace flagboard-flagstore. The project's variable
# set (factory-azure) carries the Azure credentials, so a hand apply needs no Azure secret. See README.md.
# The block names the workspace (TF_WORKSPACE only selects one that exists), so the first init creates it;
# the organization comes from TF_CLOUD_ORGANIZATION.
terraform {
  cloud {
    workspaces {
      name    = "flagboard-flagstore"
      project = "flagboard"
    }
  }
}
