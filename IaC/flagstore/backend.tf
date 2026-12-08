# State lives in HCP Terraform, in flagboard's project, as the workspace flagboard-flagstore. The project's variable
# set (factory-azure) carries the Azure credentials, so a hand apply needs no Azure secret. See README.md.
terraform {
  cloud {}
}
