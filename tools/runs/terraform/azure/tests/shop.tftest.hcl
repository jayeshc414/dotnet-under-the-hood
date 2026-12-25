# No Azure needed: the provider is a stand-in that makes up ids.
mock_provider "azurerm" {}

variables {
  subscription_id = "00000000-0000-0000-0000-000000000000"
  admins_id       = "11111111-1111-1111-1111-111111111111"
  env             = "prod"
}

run "a_shop_for_each_city" {
  command = plan

  assert {
    condition     = length(azurerm_linux_web_app.shop) == 3
    error_message = "There should be three shops."
  }
  assert {
    condition     = alltrue([for app in azurerm_linux_web_app.shop : app.https_only])
    error_message = "A shop can be reached without https."
  }
  assert {
    condition     = azurerm_storage_account.files.account_replication_type == "ZRS"
    error_message = "In production, files belong into more than one building."
  }
}

run "no_other_environments" {
  command = plan
  variables {
    env = "test"
  }
  expect_failures = [var.env]
}
