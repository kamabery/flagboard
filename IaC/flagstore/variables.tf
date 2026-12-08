variable "apps" {
  description = "The apps whose flags live here: two tables each, one named after the app and one <app>audit (so an app is letters and digits, 3 to 58, starting with a letter, and does not end in audit)."
  type        = list(string)
  default     = ["flagboard"]

  validation {
    condition     = alltrue([for a in var.apps : can(regex("^[A-Za-z][A-Za-z0-9]{2,62}$", a))])
    error_message = "Each app must be a valid table name: letters and digits only, 3 to 63, starting with a letter."
  }

  # Azure table names stop at 63 characters, and each app also gets "<app>audit".
  validation {
    condition     = alltrue([for a in var.apps : length(a) <= 58])
    error_message = "Each app may be at most 58 characters, so that its <app>audit table (5 more) is still a valid table name."
  }

  # Table names are case-insensitive, so "TodoAUDIT" would collide with the audit table of an app named "todo".
  validation {
    condition     = alltrue([for a in var.apps : !endswith(lower(a), "audit")])
    error_message = "An app name may not end in audit (in any case): that name belongs to an app's <app>audit table."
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
