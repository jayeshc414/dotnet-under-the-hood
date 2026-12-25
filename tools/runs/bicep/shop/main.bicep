targetScope = 'resourceGroup'

@description('Short name of the environment, part of every resource name.')
@allowed(['dev', 'prod'])
param env string

param location string = resourceGroup().location

@description('The Entra group that administers the database.')
param dbAdmins { name: string, objectId: string }

var name = 'shop-${env}'
var prod = env == 'prod'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${name}'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30, workspaceCapping: { dailyQuotaGb: prod ? 5 : 1 } }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${name}'
  location: location
  kind: 'web'
  properties: { Application_Type: 'web', WorkspaceResourceId: logs.id }
}

resource plan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: 'plan-${name}'
  location: location
  kind: 'linux'
  sku: { name: prod ? 'P0v3' : 'B1', capacity: prod ? 2 : 1 }
  properties: { reserved: true }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'sql-${name}'
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: dbAdmins.name
      sid: dbAdmins.objectId
      tenantId: tenant().tenantId
    }
  }

  resource db 'databases' = {
    name: 'orders'
    location: location
    sku: { name: prod ? 'GP_S_Gen5_2' : 'Basic' }
  }
}

resource files 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'st${uniqueString(resourceGroup().id)}'
  location: location
  kind: 'StorageV2'
  sku: { name: prod ? 'Standard_ZRS' : 'Standard_LRS' }
  properties: { allowSharedKeyAccess: false, allowBlobPublicAccess: false, minimumTlsVersion: 'TLS1_2' }
}

resource web 'Microsoft.Web/sites@2024-11-01' = {
  name: 'app-${name}'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      healthCheckPath: '/healthz'
      appSettings: [
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
        { name: 'ConnectionStrings__Orders', value: 'Server=${sql.properties.fullyQualifiedDomainName};Database=${sql::db.name};Authentication=Active Directory Default' }
        { name: 'Files__Url', value: files.properties.primaryEndpoints.blob }
      ]
    }
  }
}

var blobDataContributor = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')

resource mayWriteFiles 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(files.id, web.id, blobDataContributor)
  scope: files
  properties: { principalId: web.identity.principalId, principalType: 'ServicePrincipal', roleDefinitionId: blobDataContributor }
}

output url string = 'https://${web.properties.defaultHostName}'
