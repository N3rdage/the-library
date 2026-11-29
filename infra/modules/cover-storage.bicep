// Storage Account + book-covers blob container for the cover-mirroring
// service. Storage is Standard_LRS — cheapest, single-region durability
// fine for non-critical mirrored content (the upstream URL is the source
// of truth; if a region goes hard-offline we re-mirror from upstream on
// recovery). Container is public-read so <img src> tags work without
// SAS-token complexity; the URLs are non-sensitive (cover thumbnails are
// public-domain content).
//
// Connection string lands in Key Vault as CoverStorageConnectionString;
// app-config.bicep resolves it via a KV reference for both prod and
// staging slots. App-side identity-based auth is a possible follow-up.
param location string
param tags object
param storageAccountName string
param keyVaultName string

// Each slot's system-assigned identity gets Storage Blob Data Contributor on
// its own covers container (prod on book-covers, staging on
// book-covers-staging), so the app can read and write covers through its
// identity rather than the account key, and staging cannot write into the
// production container.
param appServicePrincipalId string
param stagingSlotPrincipalId string

// Two containers — one per slot — share a single storage account. Mirrors
// the slot-isolation pattern used for SQL (one server, two databases). Keys
// like `editions/{id}.jpg` would collide across slots if both wrote to the
// same container, since prod and staging DBs assign IDs independently.
param prodContainerName string = 'book-covers'
param stagingContainerName string = 'book-covers-staging'

// Private container for Bookshelf APKs built on demand by
// .github/workflows/bookshelf-apk.yml. No anonymous access and no published
// link: Drew downloads a build with his own Azure login. This module creates
// the container; the workflow's upload identity holds one data role on it and can only
// upload to and prune it, so the container must exist before the first build.
param bookshelfBuildsContainerName string = 'bookshelf-builds'

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  tags: tags
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    // Allow public-read blob URLs at the container level. Account-level
    // anonymous access is permitted so the container's public-read setting
    // takes effect; no anonymous WRITE is ever exposed (writes require the
    // account key from the connection string).
    allowBlobPublicAccess: true
    accessTier: 'Hot'
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      bypass: 'AzureServices'
    }
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storageAccount
  name: 'default'
  properties: {
    cors: {
      corsRules: []
    }
  }
}

resource prodContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: prodContainerName
  properties: {
    // Blob-level public read — anyone with the URL can GET, no listing.
    publicAccess: 'Blob'
  }
}

resource stagingContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: stagingContainerName
  properties: {
    publicAccess: 'Blob'
  }
}

// Storage Blob Data Contributor, scoped to one container per slot identity.
var storageBlobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

resource appProdContainerRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(prodContainer.id, appServicePrincipalId, storageBlobDataContributorRoleId)
  scope: prodContainer
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalId: appServicePrincipalId
    principalType: 'ServicePrincipal'
  }
}

resource stagingContainerRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(stagingContainer.id, stagingSlotPrincipalId, storageBlobDataContributorRoleId)
  scope: stagingContainer
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalId: stagingSlotPrincipalId
    principalType: 'ServicePrincipal'
  }
}

resource bookshelfBuildsContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: bookshelfBuildsContainerName
  properties: {
    publicAccess: 'None'
  }
}

// Build the connection string from the account's primary key and write it
// to KV. Pattern matches ai-services.bicep — secrets that derive from
// resources we provision here stay out of deployment params.
resource kv 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: keyVaultName
}

var primaryKey = storageAccount.listKeys().keys[0].value
var connectionString = 'DefaultEndpointsProtocol=https;AccountName=${storageAccount.name};AccountKey=${primaryKey};EndpointSuffix=${environment().suffixes.storage}'

resource secretConnectionString 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: kv
  name: 'CoverStorageConnectionString'
  properties: {
    value: connectionString
  }
}

output storageAccountName string = storageAccount.name
output blobEndpoint string = storageAccount.properties.primaryEndpoints.blob
output prodContainerName string = prodContainerName
output stagingContainerName string = stagingContainerName
output bookshelfBuildsContainerName string = bookshelfBuildsContainerName
output prodPublicContainerUrl string = '${storageAccount.properties.primaryEndpoints.blob}${prodContainerName}'
output stagingPublicContainerUrl string = '${storageAccount.properties.primaryEndpoints.blob}${stagingContainerName}'
