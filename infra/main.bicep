/* What the Ancorhash API needs in Azure, apart from the Key Vault and the
relayer key, which exist already: this file only refers to them. A new key, or
a new version of it, would be a new relayer address.

It starts from Microsoft's quickstart for a function app in a Flex Consumption
plan that reaches its storage with a managed identity:
https://learn.microsoft.com/azure/azure-functions/functions-create-first-function-bicep

infra/README.md is the guide to deploy it. */

//********************************************
// Parameters
//********************************************

@description('Region of every resource: the one of the Key Vault. It must be a region where the Flex Consumption plan is available.')
@minLength(1)
param location string

@description('Name of the Function App. Its host name is <name>.azurewebsites.net, so the name must be free in all of Azure.')
@minLength(2)
@maxLength(40)
param functionAppName string

@description('Name of the Key Vault that holds the relayer key and the secrets of the app. It exists already, in the resource group of this deployment, and uses the Azure RBAC permission model.')
@minLength(3)
@maxLength(24)
param keyVaultName string

@description('Name of the relayer key in the vault, without a version.')
param relayerKeyName string = 'ancorhash-relayer'

@description('Origins of the site that may call the API from a browser (CORS): scheme and host, with no path and no slash at the end. For example https://ancorhash.io.')
@minLength(1)
param siteOrigins string[]

@description('Address of AncorhashRegistry, with its EIP-55 checksum. The default is the registry on Ethereum Sepolia.')
param registryAddress string = '0x929673BD5629c84453aA1d2d733aA31836E62fCE'

@description('Daily cap on what the Log Analytics workspace takes in, in GB. A string, because Bicep has no decimal numbers: it is read as a number.')
param logsDailyCapGb string = '0.5'

//********************************************
// Variables
//********************************************

// One instance at most. The rate limits, the memory of pending transactions
// and the lock on the relayer's nonce live in the memory of one instance, and
// one instance is also a ceiling on the cost. The app has HTTP triggers only,
// which scale together as one group: with any other trigger there would be
// another group, with an instance of its own.
var maximumInstanceCount = 1
var instanceMemoryMB = 2048

// The container that holds the package of the code. The storage account is of
// this app alone.
var deploymentContainerName = 'app-package'

// Built-in roles, by id: looked up with `az role definition list --name "<role>"`.
// On its storage account the app has the roles of Microsoft's quickstart.
var storageRoleIds = [
  'b7e6dc6d-f1e8-4753-8033-0f276bb0955b' // Storage Blob Data Owner
  'ba92f5b4-2d11-453d-a403-e96b0029c9fe' // Storage Blob Data Contributor
  '974c5e8b-45b9-4653-ba55-5f855dd0fb88' // Storage Queue Data Contributor
  '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3' // Storage Table Data Contributor
]
// On the vault it has two, and no others.
var keyVaultSecretsUserRoleId = '4633458b-17de-408a-b874-0445c86b69e6'
var keyVaultCryptoUserRoleId = '12338af0-0e69-4776-bea7-57ae8d297424'

//********************************************
// What exists already
//********************************************

resource vault 'Microsoft.KeyVault/vaults@2026-05-15' existing = {
  name: keyVaultName
}

resource relayerKey 'Microsoft.KeyVault/vaults/keys@2026-05-15' existing = {
  parent: vault
  name: relayerKeyName
}

//********************************************
// Logs
//********************************************

resource logs 'Microsoft.OperationalInsights/workspaces@2026-03-01' = {
  name: 'log-${functionAppName}'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    // Past the cap the workspace takes in nothing more until its daily reset.
    // The cap is not exact: some data over it is still taken in, and billed.
    workspaceCapping: {
      dailyQuotaGb: json(logsDailyCapGb)
    }
  }
}

resource applicationInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${functionAppName}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
    // Unlike the quickstart, local authentication stays on: the connection
    // string in the app settings is all the host and the worker need. The
    // guide says what turning it off takes.
    DisableLocalAuth: false
  }
}

//********************************************
// Storage of the app
//********************************************

resource storage 'Microsoft.Storage/storageAccounts@2026-09-01' = {
  name: 'st${uniqueString(resourceGroup().id, functionAppName)}'
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    // No account keys: the app reaches its storage with its identity.
    allowSharedKeyAccess: false
    dnsEndpointType: 'Standard'
    minimumTlsVersion: 'TLS1_2'
    networkAcls: {
      bypass: 'AzureServices'
      defaultAction: 'Allow'
    }
    publicNetworkAccess: 'Enabled'
  }

  resource blobServices 'blobServices' = {
    name: 'default'

    resource deploymentContainer 'containers' = {
      name: deploymentContainerName
      properties: {
        publicAccess: 'None'
      }
    }
  }
}

//********************************************
// Identity of the app, and what it may do
//********************************************

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'id-${functionAppName}'
  location: location
}

resource storageRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for roleId in storageRoleIds: {
    name: guid(storage.id, identity.id, roleId)
    scope: storage
    properties: {
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleId)
      principalId: identity.properties.principalId
      principalType: 'ServicePrincipal'
    }
  }
]

// To list and read the secrets of the vault, which the app loads as configuration.
resource vaultSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, keyVaultSecretsUserRoleId)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUserRoleId)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// To read the public key of the relayer and sign with it: on that key alone.
resource relayerKeyCryptoUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(relayerKey.id, identity.id, keyVaultCryptoUserRoleId)
  scope: relayerKey
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultCryptoUserRoleId)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

//********************************************
// The plan and the Function App
//********************************************

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: 'plan-${functionAppName}'
  location: location
  kind: 'functionapp'
  sku: {
    tier: 'FlexConsumption'
    name: 'FC1'
  }
  properties: {
    reserved: true
  }
}

resource functionApp 'Microsoft.Web/sites@2025-03-01' = {
  name: functionAppName
  location: location
  kind: 'functionapp,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      minTlsVersion: '1.2'
      // Nothing sits in front of the API: the browser calls it from the site.
      cors: {
        allowedOrigins: siteOrigins
        supportCredentials: false
      }
    }
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storage.properties.primaryEndpoints.blob}${deploymentContainerName}'
          authentication: {
            type: 'UserAssignedIdentity'
            userAssignedIdentityResourceId: identity.id
          }
        }
      }
      // No always ready instances: the plan scales to zero.
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: instanceMemoryMB
      }
      runtime: {
        name: 'dotnet-isolated'
        version: '10.0'
      }
    }
  }
  // The app must not start before it can read its storage and its vault.
  dependsOn: [
    storageRoles
    vaultSecretsUser
    relayerKeyCryptoUser
  ]

  // None of these is a secret. The secrets of the app are secrets of the
  // vault, loaded through KeyVault__Uri: Api--KeyHashes, Turnstile--SecretKey
  // and Blockchain--Networks--11155111--RpcUrl. FUNCTIONS_WORKER_RUNTIME and
  // AZURE_FUNCTIONS_ENVIRONMENT are left out on purpose: this plan refuses the
  // first, and without the second the environment is Production.
  resource appSettings 'config' = {
    name: 'appsettings'
    properties: {
      AzureWebJobsStorage__accountName: storage.name
      AzureWebJobsStorage__credential: 'managedidentity'
      AzureWebJobsStorage__clientId: identity.properties.clientId
      APPLICATIONINSIGHTS_CONNECTION_STRING: applicationInsights.properties.ConnectionString
      // So that DefaultAzureCredential picks the user-assigned identity.
      AZURE_CLIENT_ID: identity.properties.clientId
      KeyVault__Uri: vault.properties.vaultUri
      Blockchain__RegistryAddress: registryAddress
      Blockchain__Relayer__KeyVaultUri: vault.properties.vaultUri
      Blockchain__Relayer__KeyName: relayerKeyName
      Blockchain__Networks__11155111__Name: 'Ethereum Sepolia'
      Blockchain__Networks__11155111__NativeCoinId: 'ethereum'
      Blockchain__Networks__11155111__IsTestnet: 'true'
      Blockchain__Networks__11155111__ExplorerUrl: 'https://sepolia.etherscan.io'
      // The header in which the platform writes the caller's address. On this
      // plan the app sees the same connection for every caller, 127.0.0.1, and
      // the platform puts the caller's address in CLIENT-IP, in place of
      // whatever the caller sent under that name: verified on 11 December 2026.
      // The limit per address of the demo counts on it, so check 4 of the guide
      // verifies it again after every deployment.
      Demo__ClientAddressHeader: 'CLIENT-IP'
    }
  }
}

//********************************************
// Outputs
//********************************************

@description('Host name of the API: the site calls https://<host name>.')
output functionAppHostName string = functionApp.properties.defaultHostName

@description('Principal id of the identity of the app, to check its role assignments.')
output identityPrincipalId string = identity.properties.principalId
