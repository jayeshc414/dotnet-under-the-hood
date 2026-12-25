# The same shop as in ../../bicep, for Azure. It's only checked here, never deployed.
terraform {
  required_version = ">= 1.11"
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 5.0"
    }
  }
}

provider "azurerm" {
  features {}
  subscription_id = var.subscription_id
}

variable "subscription_id" {
  type = string
}

variable "admins_id" {
  type        = string
  description = "The group in Entra ID that looks after the database."
}

variable "env" {
  type = string
  validation {
    condition     = contains(["dev", "prod"], var.env)
    error_message = "Only dev and prod."
  }
}

variable "cities" {
  type    = set(string)
  default = ["berlin", "delhi", "boston"]
}

locals {
  prod = var.env == "prod"
}

resource "azurerm_resource_group" "shop" {
  name     = "shop-${var.env}"
  location = "westeurope"
}

resource "azurerm_storage_account" "files" {
  name                     = "shopfiles${var.env}"
  resource_group_name      = azurerm_resource_group.shop.name
  location                 = azurerm_resource_group.shop.location
  account_tier             = "Standard"
  account_replication_type = local.prod ? "ZRS" : "LRS"
  min_tls_version          = "TLS1_2"
}

resource "azurerm_mssql_server" "shop" {
  name                = "shop-sql-${var.env}"
  resource_group_name = azurerm_resource_group.shop.name
  location            = azurerm_resource_group.shop.location
  version             = "12.0"
  minimum_tls_version = "1.2"

  azuread_administrator {
    login_username              = "shop-db-admins"
    object_id                   = var.admins_id
    azuread_authentication_only = true
  }
}

resource "azurerm_mssql_database" "orders" {
  name      = "orders"
  server_id = azurerm_mssql_server.shop.id
  sku_name  = local.prod ? "S1" : "Basic"

  lifecycle {
    prevent_destroy = true
  }
}

resource "azurerm_service_plan" "shop" {
  name                = "shop-${var.env}"
  resource_group_name = azurerm_resource_group.shop.name
  location            = azurerm_resource_group.shop.location
  os_type             = "Linux"
  sku_name            = local.prod ? "P0v3" : "B1"
}

resource "azurerm_linux_web_app" "shop" {
  for_each = var.cities

  name                = "shop-${each.key}-${var.env}"
  resource_group_name = azurerm_resource_group.shop.name
  location            = azurerm_resource_group.shop.location
  service_plan_id     = azurerm_service_plan.shop.id
  https_only          = true

  identity {
    type = "SystemAssigned"
  }

  site_config {
    minimum_tls_version = "1.2"
    application_stack {
      dotnet_version = "10.0"
    }
  }

  app_settings = {
    Database = "Server=${azurerm_mssql_server.shop.fully_qualified_domain_name};Database=${azurerm_mssql_database.orders.name};Authentication=Active Directory Default"
  }
}

resource "azurerm_role_assignment" "files" {
  for_each = azurerm_linux_web_app.shop

  scope              = azurerm_storage_account.files.id
  role_definition_id = "/providers/Microsoft.Authorization/roleDefinitions/ba92f5b4-2d11-453d-a403-e96b0029c9fe"
  principal_id       = each.value.identity[0].principal_id
}

output "urls" {
  value = { for city, app in azurerm_linux_web_app.shop : city => "https://${app.default_hostname}" }
}
