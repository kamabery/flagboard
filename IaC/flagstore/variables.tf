variable "apps" {
  description = "The apps whose flags live here: one table each, named after the app (letters and digits, 3 to 63, starting with a letter: an Azure table name)."
  type        = list(string)
  default     = ["flagboard"]

  validation {
    condition     = alltrue([for a in var.apps : can(regex("^[A-Za-z][A-Za-z0-9]{2,62}$", a))])
    error_message = "Each app must be a valid table name: letters and digits only, 3 to 63, starting with a letter."
  }
}

variable "writers" {
  description = "Who writes flag rows, by name: Entra object ids that get Storage Table Data Contributor on the account. The factory's az sign-in (deploy step 6a) is one; flagboard's API identities get theirs from flagboard's own root."
  type        = map(string)

  validation {
    condition     = alltrue([for id in values(var.writers) : can(regex("^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$", id))])
    error_message = "Each writer must be an Entra object id (a GUID)."
  }
}

variable "location" {
  description = "Where the account lives: westus2, beside flagboard's App Service previews."
  type        = string
  default     = "westus2"
}
