# The flag store root (spec 28 step 5e): one account, a table per app, writers by role, never a shared key.
# Mocked providers: these tests prove the plan's shape and need no Azure sign-in.

mock_provider "azurerm" {}
mock_provider "azapi" {}
mock_provider "random" {}

variables {
  writers = {
    factory = "00000000-0000-0000-0000-00000000000a"
  }
}

run "the_account_takes_entra_sign_in_only" {
  command = plan

  assert {
    condition     = azurerm_storage_account.flags.shared_access_key_enabled == false
    error_message = "The account must refuse shared keys: every reader and writer signs in with Entra."
  }

  assert {
    condition     = azurerm_storage_account.flags.min_tls_version == "TLS1_2" && azurerm_storage_account.flags.allow_nested_items_to_be_public == false
    error_message = "The account must require TLS 1.2 and allow no public blobs."
  }

  assert {
    condition     = azurerm_storage_account.flags.location == "westus2" && azurerm_resource_group.flags.name == "rg-flagboard-flagstore"
    error_message = "The store lives in rg-flagboard-flagstore in westus2, beside flagboard's previews."
  }
}

run "each_app_gets_its_own_table" {
  command = plan

  variables {
    apps = ["flagboard", "todoapp"]
  }

  assert {
    condition     = join(",", sort(keys(azapi_resource.table))) == "flagboard,todoapp"
    error_message = "There must be one table per app."
  }

  assert {
    condition     = azapi_resource.table["todoapp"].name == "todoapp" && azapi_resource.table["todoapp"].type == "Microsoft.Storage/storageAccounts/tableServices/tables@2023-05-01"
    error_message = "A table is named after its app and made through the control plane, which needs no data-plane key or role."
  }
}

run "each_app_gets_an_audit_table" {
  command = plan

  variables {
    apps = ["flagboard", "todoapp"]
  }

  override_resource {
    target          = azurerm_storage_account.flags
    override_during = plan
    values = {
      id = "/subscriptions/s-1/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflagsabc123"
    }
  }

  assert {
    condition     = join(",", sort([for t in azapi_resource.audit_table : t.name])) == "flagboardaudit,todoappaudit"
    error_message = "Every app must get a second table, <app>audit."
  }

  assert {
    condition     = join(",", sort(keys(azapi_resource.audit_table))) == "flagboard,todoapp"
    error_message = "The audit tables are keyed by their app, like the apps' own tables."
  }

  assert {
    condition     = alltrue([for a in ["flagboard", "todoapp"] : azapi_resource.audit_table[a].parent_id == azapi_resource.table[a].parent_id && azapi_resource.audit_table[a].type == azapi_resource.table[a].type])
    error_message = "An app's audit table lives in the same account, beside the app's own table."
  }

  assert {
    condition     = azapi_resource.audit_table["todoapp"].parent_id == "/subscriptions/s-1/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflagsabc123/tableServices/default"
    error_message = "The audit table is a table of the flag store account."
  }

  assert {
    condition     = join(",", sort(keys(azapi_resource.table))) == "flagboard,todoapp" && azapi_resource.table["todoapp"].name == "todoapp"
    error_message = "The app's own table is still there, still named after the app."
  }
}

run "the_default_registers_flagboard_alone" {
  command = plan

  assert {
    condition     = join(",", keys(azapi_resource.table)) == "flagboard"
    error_message = "With no apps given, flagboard is the one app registered."
  }
}

run "each_writer_gets_table_data_contributor_on_the_account" {
  command = plan

  variables {
    writers = {
      factory = "00000000-0000-0000-0000-00000000000a"
      kurt    = "00000000-0000-0000-0000-00000000000b"
    }
  }

  assert {
    condition     = join(",", sort(keys(azurerm_role_assignment.writer))) == "factory,kurt"
    error_message = "Every writer must get one role assignment."
  }

  assert {
    condition     = azurerm_role_assignment.writer["kurt"].role_definition_name == "Storage Table Data Contributor" && azurerm_role_assignment.writer["kurt"].principal_id == "00000000-0000-0000-0000-00000000000b"
    error_message = "A writer gets Storage Table Data Contributor, and nothing broader."
  }
}

run "an_app_name_that_is_not_a_table_name_is_refused" {
  command = plan

  variables {
    apps = ["todo-app"]
  }

  expect_failures = [var.apps]
}

run "an_app_name_ending_in_audit_is_refused" {
  command = plan

  variables {
    apps = ["flagboard", "flagboardaudit"]
  }

  expect_failures = [var.apps]
}

run "an_app_name_ending_in_audit_in_any_case_is_refused" {
  command = plan

  variables {
    apps = ["TodoAUDIT"]
  }

  expect_failures = [var.apps]
}

run "an_app_name_too_long_for_its_audit_table_is_refused" {
  command = plan

  variables {
    # 59 characters: the app's own table would fit (63), but "<app>audit" would be 64.
    apps = ["a2345678901234567890123456789012345678901234567890123456789"]
  }

  expect_failures = [var.apps]
}

run "an_app_name_of_58_characters_is_accepted" {
  command = plan

  variables {
    apps = ["a234567890123456789012345678901234567890123456789012345678"]
  }

  assert {
    condition     = azapi_resource.audit_table["a234567890123456789012345678901234567890123456789012345678"].name == "a234567890123456789012345678901234567890123456789012345678audit"
    error_message = "58 characters leaves room for the audit suffix: 63, the longest table name."
  }
}

run "a_writer_that_is_not_an_object_id_is_refused" {
  command = plan

  variables {
    writers = {
      factory = "factory-admin@example.com"
    }
  }

  expect_failures = [var.writers]
}

run "the_output_is_each_apps_flags_table_value" {
  command = plan

  override_resource {
    target          = azurerm_storage_account.flags
    override_during = plan
    values = {
      id = "/subscriptions/s-1/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflagsabc123"
    }
  }

  assert {
    condition     = output.flags_table["flagboard"].name == "flagboard" && output.flags_table["flagboard"].storage_account_id == "/subscriptions/s-1/resourceGroups/rg-flagboard-flagstore/providers/Microsoft.Storage/storageAccounts/stflagsabc123"
    error_message = "The output must be the flags_table value an app's tfvars takes."
  }

  assert {
    condition     = join(",", keys(output.flags_table)) == "flagboard"
    error_message = "The output names the app's own table only, never its audit table."
  }
}
