// App Service plan, site, and staging slot only. Configuration (app settings,
// connection string, Easy Auth) lives in app-config.bicep so it can run after
// dependencies (Key Vault, AI services) are in place — otherwise we'd have a
// reference cycle (AI services need the app's principal IDs; app settings
// need the AI endpoints).
param location string
param tags object
param appServiceName string
param appServicePlanName string
param appIntegrationSubnetId string

// Linux P1v3 (Premium v3: two cores, one instance): AlwaysOn and slots, with room for
// production and the staging slot to start side by side.
resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: appServicePlanName
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: 'P1v3'
    tier: 'PremiumV3'
    capacity: 1
  }
  properties: {
    reserved: true
  }
}

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: appServiceName
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: true
    virtualNetworkSubnetId: appIntegrationSubnetId
    vnetRouteAllEnabled: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|11.0'
      alwaysOn: true
      http20Enabled: true
      webSocketsEnabled: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
    }
  }
}

// Basic-auth publishing (FTP and the SCM/Kudu site) is off: every deploy signs
// in with its identity (OIDC in GitHub Actions, Drew's login locally), so the
// username/password paths to the running app are closed. Each slot has its
// own pair of policies.
resource appFtpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: app
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource appScmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: app
  name: 'scm'
  properties: {
    allow: false
  }
}

// Staging deployment slot — GitHub Actions deploys here; swap.yml promotes to prod.
// Each slot gets its own system-assigned managed identity, so both need to be
// granted on the SQL DB (deploy.ps1 handles both).
resource stagingSlot 'Microsoft.Web/sites/slots@2023-12-01' = {
  parent: app
  name: 'staging'
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: true
    virtualNetworkSubnetId: appIntegrationSubnetId
    vnetRouteAllEnabled: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|11.0'
      alwaysOn: true
      http20Enabled: true
      webSocketsEnabled: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
    }
  }
}

resource stagingFtpPolicy 'Microsoft.Web/sites/slots/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: stagingSlot
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource stagingScmPolicy 'Microsoft.Web/sites/slots/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: stagingSlot
  name: 'scm'
  properties: {
    allow: false
  }
}

output appServiceUrl string = 'https://${app.properties.defaultHostName}'
output appServiceName string = app.name
output defaultHostName string = app.properties.defaultHostName
output customDomainVerificationId string = app.properties.customDomainVerificationId
output principalId string = app.identity.principalId
output stagingHostName string = stagingSlot.properties.defaultHostName
output stagingPrincipalId string = stagingSlot.identity.principalId
output stagingSlotName string = stagingSlot.name
