# Azure infrastructure

Provisions the Azure footprint for BookTracker into a single resource group. SQL, Key Vault and Azure OpenAI are locked behind Private Endpoints. Two things are public: the App Service (gated by Easy Auth) and the cover-storage account, whose cover containers allow anonymous blob reads so cover URLs render directly (see the Storage Account row below).

Some names in this file are placeholders: `<resource-group>`, `<sign-in-app-registration>` (the Entra app registration Easy Auth uses), `<ci-app-registration>`, `<apk-upload-app-registration>`, `<mobile-app-registration>`, `<subscription-offer-type>`, `<dns-registrar>`, and the signing-certificate SHA-1 and signature hash. The real values are Drew's to supply when he runs a command or opens the portal.

## What gets created

All tagged with `Client = Drew` and `Environment = Production`.

| Resource | Name pattern | Region | Notes |
|---|---|---|---|
| Resource group | `<resource-group>` | `australiaeast` | holds everything; tags inherited |
| Primary VNet | `booktracker-vnet` (`10.0.0.0/16`) | `australiaeast` | `app-integration` (`10.0.1.0/24`, delegated to App Service) + `private-endpoints` (`10.0.2.0/24`) |
| Secondary VNet | `booktracker-vnet-eastus2` (`10.1.0.0/16`) | `eastus2` | `private-endpoints` (`10.1.2.0/24`); hosts the OpenAI PE |
| VNet peering | `to-…` (both directions) | — | bidirectional pair so the App Service can reach the OpenAI PE |
| App Service plan | `booktracker-plan` | `australiaeast` | Linux, P1v3 (Premium v3), one instance |
| App Service | `booktracker-<hash>` | `australiaeast` | Linux, DOTNETCORE\|11.0; VNet integration with `vnetRouteAllEnabled` |
| Staging slot | `staging` on the App Service | `australiaeast` | own system-assigned identity; CI deploys here, `swap.yml` promotes |
| System-assigned managed identities | on prod + staging slots | — | granted SQL DB roles + Key Vault Secrets User + Cognitive Services User on OpenAI |
| Azure SQL logical server | `booktracker-sql-<hash>` | `australiaeast` | **AAD-only auth**; `publicNetworkAccess = Disabled` by default |
| Azure SQL database (prod) | `booktracker` | `australiaeast` | Standard S0, 10 DTU; reached by the prod slot only |
| Azure SQL database (staging) | `booktracker-staging` | `australiaeast` | Standard S0, 10 DTU; reached by the staging slot only. Empty on first deploy — the deploy-time migration bundle creates the schema (see `.github/workflows/deploy.yml`). |
| Azure SQL Private Endpoint | `booktracker-sql-<hash>-pe` | `australiaeast` | in primary `private-endpoints` subnet; serves both DBs |
| Key Vault | `booktracker-kv-<hash>` | `australiaeast` | Standard, RBAC auth, `defaultAction = Deny`; holds AuthClientSecret + AI keys |
| Key Vault Private Endpoint | `booktracker-kv-<hash>-pe` | `australiaeast` | in primary `private-endpoints` subnet |
| Azure OpenAI account | `booktracker-openai-<hash>` | `eastus2` | S0; `publicNetworkAccess = Disabled`; `gpt-4o` deployment, Standard SKU, capacity 10 |
| Azure OpenAI Private Endpoint | `booktracker-openai-<hash>-pe` | `eastus2` | in secondary `private-endpoints` subnet |
| Private DNS zones | `privatelink.database.windows.net`, `privatelink.vaultcore.azure.net`, `privatelink.openai.azure.com` | global | each linked to both VNets so the App resolves PE IPs |
| Log Analytics workspace | `booktracker-logs` | `australiaeast` | 30-day retention |
| Application Insights | `booktracker-ai` | `australiaeast` | workspace-based, wired to the App Service |
| Storage Account (covers) | `booktrackercovers<hash>` | `australiaeast` | Standard_LRS, `book-covers` container with `publicAccess = Blob` so cover URLs render in `<img src>` without SAS tokens. Connection string lands in KV as `CoverStorageConnectionString`. Also holds the private `bookshelf-builds` container (no anonymous access) that `.github/workflows/bookshelf-apk.yml` uploads on-demand Bookshelf APKs to, downloaded by Drew with his own Azure login (no link or artifact is published). |

The App Service uses **Easy Auth v2** pointed at the `<sign-in-app-registration>` Entra app registration. With `appRoleAssignmentRequired = true` set on its service principal, only users/groups assigned to the enterprise app can sign in.

### Why eastus2

The Azure OpenAI account lives in `eastus2`, not `australiaeast`. `gpt-4o` is retired in `australiaeast` with no successor there, so a second region is required. The eastus2 VNet exists solely to host the OpenAI PE; cross-region traffic from the App Service flows through the VNet peering.

Microsoft Foundry (Claude on Azure) is **not provisioned** — the subscription's offer type (`<subscription-offer-type>`, Drew's to confirm in the portal) is one Microsoft excludes from Claude eligibility on Foundry. The `MicrosoftFoundry` provider therefore won't appear in the app's runtime picker; direct Anthropic API (public, no Azure resource) remains the way to reach Claude. See `TODO.md` for the follow-up to add Foundry once on an EA / MCA-E subscription.

## Network topology

```
Internet → App Service (australiaeast, public, Easy Auth)
              │ VNet integration (vnetRouteAllEnabled)
              ▼
       primary VNet (10.0.0.0/16, australiaeast)
           ├── PE → SQL (australiaeast)
           └── PE → Key Vault (australiaeast)
              │ peering
              ▼
       secondary VNet (10.1.0.0/16, eastus2)
           └── PE → Azure OpenAI (eastus2)
```

Each Private DNS Zone is linked to both VNets so the App Service (resolving via the australiaeast VNet) gets the private IP regardless of which side of the peer hosts the resource.

## Secrets and Key Vault references

All secret App Settings resolve via `@Microsoft.KeyVault(SecretUri=…)` references:

| App setting | KV secret | Source |
|---|---|---|
| `MICROSOFT_PROVIDER_AUTHENTICATION_SECRET` | `AuthClientSecret` | rotated by `deploy.ps1` (2-year expiry) |
| `AI__AzureOpenAI__ApiKey` | `AIAzureOpenAIApiKey` | written by `ai-services.bicep` via `listKeys()` — never seen by the deploy script |
| `AI__Anthropic__ApiKey` | `AIAnthropicApiKey` | optional; set with `infra/set-api-key.ps1` (or `-AnthropicApiKey` on a first deploy) |
| `Trove__ApiKey` | `TroveApiKey` | optional; set with `infra/set-api-key.ps1` (or `-TroveApiKey` on a first deploy) |

App Service caches resolved KV values; a new secret version takes effect on the next reference refresh. `set-api-key.ps1` and the Easy Auth rotation ask production and every slot to refresh at once; otherwise App Service picks up a new version on its next refresh (about a day) or when you press "Refresh Key Vault references" in the portal.

**KV references are always emitted.** Every deploy writes the four KV-reference app settings above regardless of whether `-AnthropicApiKey` / `-TroveApiKey` is supplied on that run. The reference is stable; the *secret* is only written to Key Vault when the corresponding key param is non-empty. A deploy without the key therefore leaves the existing secret (and reference resolution) untouched. An un-provisioned secret resolves as empty to the app, which silently drops the provider from the picker.

### Slot-sticky settings

The following app settings are marked `slotConfigNames.appSettingNames` so they stay pinned to their slot during a swap (rather than moving with the code):

- `ASPNETCORE_ENVIRONMENT`
- `MICROSOFT_PROVIDER_AUTHENTICATION_SECRET`
- `AI__Anthropic__ApiKey`
- `AI__AzureOpenAI__ApiKey`
- `AI__AzureOpenAI__Endpoint`
- `AI__AzureOpenAI__Deployment`
- `AI__DefaultProvider`
- `Trove__ApiKey`

The connection string `DefaultConnection` is also slot-sticky (`slotConfigNames.connectionStringNames`). Prod points at `booktracker`, staging points at `booktracker-staging`; without the pin a swap would land the formerly-staging code on the prod URL still pointing at the staging DB, an immediate prod outage.

Reason: if keys moved with the code, a swap followed by a redeploy without the key would let the Anthropic key drift between slots and get lost. Making keys and AI config slot-bound means swaps are purely code-shaped — secrets, environment, and database all stay where they were configured.

### Staging is a real environment

Prod and staging hit **separate databases** (`booktracker` vs `booktracker-staging` on the same SQL server). Each slot's managed identity is granted only on its own DB. Implications:

- Schema migrations are tested on staging *before* they hit prod data — the `swap.yml` slot-swap is a real rollback story for code.
- A newly created staging DB starts **empty**; the deploy-time migration bundle (see `.github/workflows/deploy.yml`) builds the schema. Empty staging catches schema syntax errors but **misses every data-shape failure** (NOT NULL with existing nulls, unique-index dedup violations, FK orphans, type-conversion failures, performance-on-real-data). For migrations tagged `review:` the safe pattern is to refresh staging from prod first with the `refresh-staging-db.yml` workflow (see GitHub Actions CI/CD below), then run the staging deploy so the migration meets the copied data.

## Prereqs

- PowerShell 7+ on Windows.
- An Azure subscription where you have Owner (or Contributor + User Access Administrator).
- An Entra tenant where you can create app registrations (`Application.ReadWrite.All` + `Directory.Read.All` on the signed-in user is sufficient).
- You must run `deploy.ps1` as a **user** (not a service principal) — the script sets the signed-in user as the SQL AAD admin.

Required PowerShell modules (auto-installed to `CurrentUser` on first run): `Az.Accounts`, `Az.Resources`, `Microsoft.Graph.Applications`, `Microsoft.Graph.Users`, `SqlServer` (v22+ for AAD token auth).

## Deploy

```powershell
cd infra
./deploy.ps1
```

The script uses the signed-in Azure account's subscription, prints its name and asks `(y/N)` before deploying. `-TenantId` / `-SubscriptionId` can be passed to pick a different subscription than the signed-in one (no prompt then).

Optional parameters:

| Param | Default | Purpose |
|---|---|---|
| `-Location` | `australiaeast` | primary region |
| `-AppName` | `booktracker` | base name for resources |
| `-EnterpriseAppName` | `<sign-in-app-registration>` | enterprise app name for Easy Auth |
| `-CustomDomain` | _empty_ | bind a custom hostname (e.g. `books.silly.ninja`) — see below |
| `-SecondaryLocation` | `eastus2` | region for the AI VNet + OpenAI account |
| `-DevClientIp` | _empty_ | optional IPv4 to whitelist on the SQL firewall for ad-hoc local EF migrations; leave blank to keep SQL fully private |
| `-AnthropicApiKey` | _not set_ | optional `sk-ant-…` as a `SecureString` (`Read-Host -AsSecureString`), so the key never sits in shell history or a process listing; when supplied it's stored in Key Vault and exposed via a KV ref |
| `-TroveApiKey` | _not set_ | optional NLA Trove API key as a `SecureString`, same handling; when supplied it's stored in Key Vault and exposed via a KV ref |
| `-GitHubOidcAppName` | _empty_ | display name of the app registration GitHub Actions signs in as; when supplied it is granted `db_owner` on both databases (step 6 below). Needed once before `refresh-staging-db.yml` can run, and again only if that identity is recreated |

What the script does:
1. Signs you in to Azure + Microsoft Graph.
2. Creates the `<sign-in-app-registration>` app registration + service principal if missing; sets `appRoleAssignmentRequired = true`.
3. Rotates a 2-year client secret for Easy Auth.
4. Runs `main.bicep` at subscription scope (creates the RG + everything else).
5. Registers the App Service's Easy Auth callback URL on the app registration.
6. Temporarily flips SQL `publicNetworkAccess` on, opens a temp firewall rule for the script's public IP (checked first by `infra/PublicIpv4.psm1`, which `dump-prod-to-json.ps1`, `refresh-local-db.ps1` and `grant-ci-db-owner.ps1` share; it accepts only one public IPv4 address and is tested by `infra/tests/PublicIpv4.Tests.ps1`), connects with AAD auth, grants the prod managed identity `db_datareader/writer` on the prod DB and the staging managed identity the same on the staging DB (each identity only sees its own DB; the prod-DB grant also drops any staging-identity grant found on the prod DB, and an idempotent revoke removes any `db_ddladmin` grant from the app identities), then restores SQL back to private. If `-GitHubOidcAppName` is supplied, the script also grants that identity `db_owner` (with `db_datareader/writer/ddladmin`) on both DBs — that's the identity the deploy-time migration bundle authenticates as, and the one `refresh-staging-db.yml` uses to set the database users in the copy of production it puts on staging.

### Local EF migrations

With SQL on a Private Endpoint by default, `dotnet ef database update` from a developer laptop won't reach the server. Two options:

- Re-run `deploy.ps1` with `-DevClientIp <your.ipv4>`. This both creates a `DevClient` firewall rule and flips `publicNetworkAccess` to `Enabled`. Re-run without the flag later to seal it back up.
- Or let CI apply the migration — push to `main`, the `deploy.yml` workflow's deploy-time bundle step (`dotnet ef migrations bundle` + apply against `booktracker-staging` via AAD auth) handles it.

### Refresh the local dev DB with a copy of prod

For realistic local testing (dedup UI, bulk scans, AI features against real data) the local Docker SQL Server can be refreshed from prod via BACPAC:

```powershell
./infra/refresh-local-db.ps1
```

`-TenantId` / `-SubscriptionId` can be passed to pick a different subscription than the signed-in one.

What it does:

1. Signs in to Azure, locates the prod SQL server (`booktracker-sql-<suffix>` in `<resource-group>`).
2. Temporarily enables SQL public network access + opens a firewall rule for the caller's IP (same pattern `deploy.ps1` uses).
3. Runs `SqlPackage /a:Export` with AAD auth; lands the `.bacpac` in `./artifacts/` (gitignored).
4. Restores the firewall state in `finally` even if the export aborts, then reads the server's rules and public access back; `deploy.ps1`, `dump-prod-to-json.ps1`, `refresh-local-db.ps1`, `grant-ci-db-owner.ps1` and `import-set.ps1` all do this check (`infra/SqlFirewallCleanup.psm1`, tested by `infra/tests/SqlFirewallCleanup.Tests.ps1`, for local runs only), and when the clean-up did not hold, or could not be confirmed, they print the exact commands to run by hand and exit non-zero.
5. Prompts before clobbering the local DB (skip with `-Force` on re-runs).
6. Drops the local `BookTracker` DB and `SqlPackage /a:Import`s the BACPAC into the `booktracker-db` container on `localhost:1433`.

Prereqs:

- **SqlPackage on PATH.** Preferred install is the .NET global tool:

  ```powershell
  dotnet tool install -g microsoft.sqlpackage
  ```

  (Alternatives: Azure Data Studio's "SQL Database Projects" extension, or the standalone installer at `https://aka.ms/sqlpackage-windows`.) Open a fresh shell afterwards so the updated PATH is picked up.
- Docker running with `docker compose up -d` already applied.
- `Az.Accounts`, `Az.Resources`, `Az.Sql`, and `SqlServer` modules — auto-install on first run.

Direction: **prod → local only**. There is no reverse path — data flows into prod through normal app usage, never this script. If this branch has migrations not yet applied to prod, run `dotnet ef database update --project .\BookTracker.Data --startup-project .\BookTracker.Web` after the import.

Flags: `-SkipExport` reuses the most recent BACPAC in `./artifacts/` (handy when iterating on import). `-SkipImport` just downloads the BACPAC.

### Import a set file (staging or production)

Runs `BookTracker.Tools.SetImport` against the Azure database with the same temp-firewall and AAD pattern as the dump script. Staging is the default; a dry run is the default.

```powershell
./infra/import-set.ps1 -File .\my-set.json
./infra/import-set.ps1 -File .\my-set.json -Slot production -Apply
```

`-TenantId` / `-SubscriptionId` can be passed to pick a different subscription than the signed-in one.

`-Apply` writes the plan; `-Slot production -Apply` asks you to type the database name once signed in (the prompt names the subscription when it was not given), before the firewall changes. The script exits with the tool's own code (0 clean or written, 1 file problem or conflict with nothing written, 2 arguments, connection or database error) after removing the firewall rule and restoring public access.

### Dump prod to JSON for Claude analysis

To brainstorm shelving / categorisation / genre simplification with a Claude Project against real catalogue data:

```powershell
./infra/dump-prod-to-json.ps1
```

`-TenantId` / `-SubscriptionId` can be passed to pick a different subscription than the signed-in one.

What it does:

1. Signs in to Azure, locates the prod SQL server (same pattern as `refresh-local-db.ps1`).
2. Temporarily enables SQL public network access + opens a firewall rule for the caller's IP.
3. Builds an AAD-auth connection string (`Authentication=Active Directory Default`, same mode the prod App Service uses) and sets `ConnectionStrings__DefaultConnection`.
4. Invokes `BookTracker.Tools.SnapshotDump`, which loads the catalogue via EF Core (soft-deleted Books are excluded by the global query filter) and emits a single JSON file to `./snapshots/` (gitignored).
5. Restores the firewall state in `finally` even if the dotnet step fails.

Upload the resulting `./snapshots/booktracker-<stamp>.json` to the "BookTracker Analysis" Claude Project alongside `docs/DATA-DICTIONARY.md` and `docs/GENRE-TAXONOMY.md` to give the agent the interpretation layer for the data.

Direction: **prod → JSON only**. Read-only — no schema or data changes. Any data updates the brainstorm produces come back as EF migrations or manual SQL via the normal PR flow; the air gap is deliberate.

Prereqs:

- .NET 10 SDK on PATH.
- `Az.Accounts`, `Az.Resources`, `Az.Sql` modules — auto-install on first run.
- Caller is the prod SQL server's AAD admin (Drew is, per `deploy.ps1`'s `sqlAadAdminObjectId = $me.Id` wiring). Anyone else needs `CREATE USER ... FROM EXTERNAL PROVIDER` + `db_datareader` on the `booktracker` database first.

Flags: `-OutputPath <path>` overrides the default output location.

## GitHub Actions CI/CD

After the first `deploy.ps1` run, set up the GitHub → Azure OIDC link:

```powershell
./setup-github-oidc.ps1 -GitHubOrg 'N3rdage' -GitHubRepo 'the-library'
```

`-TenantId` / `-SubscriptionId` can be passed to pick a different subscription than the signed-in one.

The script creates a `<ci-app-registration>` app registration with federated identity credentials (one for pushes to `main` and one for the `production` GitHub Environment used by `swap.yml`; deliberately none for pull requests, and a re-run removes any it finds, because a pull request runs its own branch's workflow files and must not be able to sign in to Azure), assigns it Contributor on `<resource-group>`, and prints six GitHub repository variables for you to configure at `Settings → Secrets and variables → Actions → Variables`.

**The APK workflow uses its own identity, not `<ci-app-registration>`.** `.github/workflows/bookshelf-apk.yml` runs on pull-request branches, so it must not hold production rights. `infra/setup-bookshelf-apk-identity.ps1` (same parameters as above, minus the main-branch one) creates `<apk-upload-app-registration>` with one federated credential, for the GitHub Environment `bookshelf-apk`, and one role, Storage Blob Data Contributor on the `bookshelf-builds` container. The environment requires Drew's approval and holds the keystore and AAD values as environment secrets. Never add an environment credential for that workflow to `<ci-app-registration>`.

> **Heads-up on environment FICs.** Any workflow that opts into a GitHub Environment (`environment: production` on a job) presents a different OIDC subject claim shape — `repo:<org>/<repo>:environment:<env-name>` instead of `…:ref:refs/heads/<branch>`. If you add a new Environment to a workflow without a matching FIC on `<ci-app-registration>`, dispatch fails with `AADSTS700213: No matching federated identity record found`. Re-run `setup-github-oidc.ps1` after adding new environments — the `$desiredFics` block in the script is the source of truth.

The script also grants the CI SP the narrow permissions needed by the scheduled Easy Auth secret rotation:
- **Key Vault Secrets Officer** on the single KV in the RG (write access to `AuthClientSecret`).
- **Owner** of the `<sign-in-app-registration>` app registration (so it can rotate passwords on that specific app reg).
- **Microsoft Graph `Application.ReadWrite.OwnedBy`** as an app role (narrow — only apps the SP owns). This is the "admin consent" — the user running the script needs `Application.ReadWrite.All` or Global Admin to issue it.

The KV role assignment and app-reg ownership require the KV + app reg to already exist. If you run `setup-github-oidc.ps1` before `deploy.ps1`, those steps are skipped with a warning; re-run it after the first deploy to fill them in.

Workflows under `.github/workflows/`:
- `ci.yml` — on PRs: build the solution and run the Unit, Component and Integration test categories.
- `mobile-build.yml` — on PRs that touch Bookshelf or what it builds on: compile `BookTracker.Mobile` for Android (the required `mobile-build` check).
- `bookshelf-apk.yml` — manual, in the `bookshelf-apk` environment: build and sign a Release APK and upload it to the private `bookshelf-builds` container (uses the APK identity described above).
- `security-scan.yml` — on PRs, pushes and weekly: gitleaks secret scan.
- `notify-drew-blog.yml` — on pushes to `main` that touch `blog/**`: asks the blog repo to re-sync (skips when its token secret is absent).
- `deploy.yml` — on push to `main`: build, **apply pending EF migrations to `booktracker-staging` via the deploy-time bundle** (`dotnet ef migrations bundle` + AAD-auth apply behind a temp firewall rule), then publish + deploy to the **staging** slot. Migration apply failure blocks the slot deploy — clean fail signal, no startup-probe ambiguity. Two jobs: `package` compiles, publishes and bundles with no Azure rights and hands the package and the bundle on as an artifact; `deploy` alone can sign in to Azure and compiles nothing.
- `swap.yml` — manual: **apply pending EF migrations to `booktracker` via the same bundle pattern**, then `az webapp deployment slot swap staging -> production`. Migration apply failure aborts the swap (prod stays on old code + old schema).
- `refresh-staging-db.yml` — manual: replaces `booktracker-staging` with a copy of `booktracker`, so a migration meets real data shapes on staging before a swap. It uses Azure SQL's database copy onto the same server (no bacpac, no storage), then, in the copy, creates the staging slot identity's user with reader and writer and drops production's runtime user. With the staging slot stopped it renames the current staging database aside and the copy into place, starts the slot, and waits for `/warmup` to answer; only then is the old database deleted. A failure after the first rename puts the old database back. It shares the `sql-firewall-window` concurrency group with `deploy.yml` and `swap.yml`. Afterwards run `deploy.yml` (it has a manual trigger) to apply pending migrations to the copy. Needs the CI identity to be `db_owner` on both databases. `./infra/grant-ci-db-owner.ps1` makes that grant alone: it takes no parameters, signs you in, finds the SQL server and the CI identity itself, and must be run as the server's AAD admin. `deploy.ps1 -GitHubOidcAppName` makes the same grant as part of a full deployment. Staging then holds production's data behind the same sign-in.
- `rotate-easy-auth-secret.yml` — cron (twice yearly, 1st of every 6th month at 02:00 UTC) + manual dispatch: runs `infra/rotate-easy-auth-secret.ps1`, which generates a new password on the `<sign-in-app-registration>` app registration and writes it to KV as a new version of `AuthClientSecret`, checks that Entra accepts it (a client-credentials token request, retried for about 3 minutes), asks App Service to refresh its Key Vault references on production and every slot whose `MICROSOFT_PROVIDER_AUTHENTICATION_SECRET` points at that secret, and polls each (up to about 80 seconds, stopping as soon as every target confirms) until the reference reads `Resolved` (a versionless reference reports no active version, so where one is reported it must be the new version, and otherwise `Resolved` after the refresh is enough). Only then does it remove every other password, leaving exactly one. If any check fails or times out it removes nothing and fails with the steps to finish by hand (Portal: Environment variables, "Refresh Key Vault references" on each slot, then run the rotation again). The decision logic lives in `infra/EasyAuthRotation.psm1`, tested by `infra/tests/EasyAuthRotation.Tests.ps1` (Pester 5). Manual dispatch: `gh workflow run rotate-easy-auth-secret.yml`.

Schema migrations apply via the deploy-time bundle in `deploy.yml` / `swap.yml`. Local dev keeps `db.Database.MigrateAsync()` at startup under the `IsDevelopment` gate in `Program.cs` so `dotnet watch` Just Works without a separate `dotnet ef database update`.

## Post-deploy

Assign users/groups to the enterprise app so they can sign in:

`https://entra.microsoft.com` → **Identity** → **Applications** → **Enterprise applications** → **`<sign-in-app-registration>`** → **Users and groups** → **Add user/group**.

Unassigned users attempting to sign in will see `AADSTS501051`.

## Custom domain

Bind a custom hostname (e.g. `books.silly.ninja`) to the production slot with a free App Service Managed Certificate:

1. Run `./deploy.ps1` **without** `-CustomDomain`. The last block of output shows the `asuid.<subdomain>` TXT value and the CNAME target.
2. At your DNS host (`<dns-registrar>`), add:
   - `TXT  asuid.books  <customDomainVerificationId>`
   - `CNAME books  <app>.azurewebsites.net`
3. Wait for DNS to propagate (a few minutes to an hour; `nslookup books.silly.ninja` should resolve).
4. Re-run `./deploy.ps1 -CustomDomain books.silly.ninja`. Bicep adds the hostname binding, issues the managed cert, and binds SSL. The script also registers the custom-domain redirect URI on the `<sign-in-app-registration>` app registration.

Works for CNAME-pointed subdomains only. Apex domains (`silly.ninja`) need a different cert issuance path (A record + ALIAS or equivalent) — not covered here.

## AI provider configuration

The app supports up to three AI providers; only providers with valid config appear in the runtime toggle. App Settings are wired by `app-config.bicep` and resolve secrets from Key Vault automatically — there's no portal step for the provisioned providers.

### Anthropic (direct, public API)

The Anthropic provider hits `api.anthropic.com` directly (no Azure resource needed). To check, set or change the key, run `./infra/set-api-key.ps1` (it handles the Anthropic and Trove keys and no other secret):

```powershell
./infra/set-api-key.ps1 -Key Anthropic -Action Check
./infra/set-api-key.ps1 -Key Anthropic -Action Set
```

`Check` says whether the secret `AIAnthropicApiKey` is stored, when it was last set, and whether the reference on production and each slot resolves. `Set` asks for the key at a hidden prompt, so it stays out of shell history and process listings, stores it as a new version, and asks production and each slot to refresh their Key Vault references at once. The `AI__Anthropic__ApiKey` App Setting is a KV reference. Run `Check` afterwards to see that each reference resolves; it cannot say which version a slot holds.

A stored key cannot be read back from a laptop: the vault denies public network access, so the script goes through Azure Resource Manager, which never returns a secret's value. A lost key is replaced at the provider and set again. The decision logic lives in `infra/ApiKeySecret.psm1`, tested by `infra/tests/ApiKeySecret.Tests.ps1` (Pester 5).

`deploy.ps1 -AnthropicApiKey` (a `SecureString` from `Read-Host -AsSecureString`) is for a first deploy or a full redeploy; the script passes the key to Bicep, which writes it to Key Vault.

## ISBN lookup providers

`BookLookupService` tries Open Library first, then Google Books. Both are keyless and zero-config. A third provider, **Trove** (National Library of Australia), sits at the end of the chain and specifically catches self-published / Australian titles the other two tend to miss. Trove requires a free API key.

### Trove (optional)

Register at `https://trove.nla.gov.au/about/create-something/using-api` — approvals can take a few days. Once you have the key, set it the same way as the Anthropic key:

```powershell
./infra/set-api-key.ps1 -Key Trove -Action Set
```

`-Action Check` says whether the secret is stored, when it was last set, and whether the reference on production and each slot resolves. The script writes the key to Key Vault as `TroveApiKey` and asks both slots to refresh; the `Trove__ApiKey` App Setting is a KV reference. A stored key cannot be read back from a laptop (see the Anthropic section). `deploy.ps1 -TroveApiKey` (a `SecureString`) is for a first deploy or a full redeploy. Without a key, the Trove branch of the lookup chain is skipped silently — Open Library and Google Books continue to work as before.

### Azure OpenAI (gpt-4o, eastus2)

Provisioned automatically by `ai-services.bicep` — no manual portal step, no key handling. The Bicep:
- Creates the `booktracker-openai-<hash>` account in eastus2 with `publicNetworkAccess = Disabled`.
- Deploys `gpt-4o` (version `2024-11-20`, Standard, capacity 10).
- Writes `key1` into KV as `AIAzureOpenAIApiKey` via `listKeys()` (the deploy script never sees it).
- Adds a Private Endpoint in the eastus2 VNet so the App Service can reach it.
- Grants both App Service slot identities the `Cognitive Services User` role on the account so a future managed-identity migration is just a code change.

### Microsoft Foundry (deferred)

Not provisioned. See "Why eastus2" above and `TODO.md`.

### Local development

For local dev, copy `appsettings.Example.json` → `appsettings.Development.json` and fill in the `AI:` section with the providers you want to test (using `:` instead of `__` as the separator). Local dev hits the Azure resources only if you supply real endpoints/keys; otherwise stub or skip.

## Mobile companion — AAD setup

Required before the BookTracker.Mobile (.NET MAUI) app can sign users in and call the API. See [`docs/mobile-app-design.md`](../docs/mobile-app-design.md) for the bigger picture; this section is the click-ops runbook.

**Step 0 (on a fresh clone): copy the per-environment config template.**

```powershell
Copy-Item .\BookTracker.Mobile\AppConfig.cs.example .\BookTracker.Mobile\AppConfig.cs
```

Then edit `BookTracker.Mobile/AppConfig.cs` with the real `TenantId`, `MobileClientId`, and `ApiScope` values (you'll get those from steps 1–3 below). `AppConfig.cs` is gitignored — same pattern as `appsettings.json`. Values aren't strictly secrets (public AAD facts) but the .example pattern keeps the repo clean and dodges gitleaks false positives.

**Why this isn't fully automated by `deploy.ps1`:** native / public client app registrations have a couple of properties (the redirect URI scheme, the API permission grant) that need values which only exist later in the build pipeline — the Android signing-key SHA-1 hash for the `msauth://` redirect URI is derived from the dev keystore, which doesn't exist yet at infra-deploy time. Could automate the *initial* app reg, but you'd still come back to the portal once for the redirect URI. One trip is fine.

**Note on Bicep:** the existing `validation.allowedAudiences` in `app-config.bicep` (`['api://${authClientId}', authClientId]`) already accepts the audience MSAL produces when acquiring tokens for the API scope below. No infra change is needed.

### Step 1 — Expose the API scope on the existing `<sign-in-app-registration>` app reg

Azure Portal → Microsoft Entra ID → App registrations → `<sign-in-app-registration>` → **Expose an API**:

1. Confirm the **Application ID URI** is set to `api://<authClientId>` (where `<authClientId>` is the same App (client) ID used for `-authClientId` in `deploy.ps1`). It usually is — `validation.allowedAudiences` references this exact form.
2. **Add a scope:**
   - Scope name: `access_as_user`
   - Who can consent: **Admins and users**
   - Admin consent display name: `Access BookTracker as the signed-in user`
   - Admin consent description: `Allows the mobile companion app to call the BookTracker API on behalf of the signed-in user.`
   - User consent display name: `Access BookTracker on your behalf`
   - User consent description: `Allows the BookTracker mobile app to call the BookTracker API as you.`
   - State: **Enabled**
3. Save. Full scope identifier becomes `api://<authClientId>/access_as_user` — record this; MAUI will request it.
4. **Verify** before moving on: refresh the Expose an API page; the scope should appear in the **Scopes defined by this API** table with state `Enabled`. If it doesn't, the modal may have closed without saving — re-add it. (Step 3 below depends on this scope being live.)

### Step 2 — Register the mobile native-client app

Azure Portal → Microsoft Entra ID → App registrations → **New registration**:

- Name: `<mobile-app-registration>`
- Supported account types: **Single tenant** (matches `<sign-in-app-registration>`)
- Redirect URI: leave blank for now — set it in step 4 once the Android signing-key hash is known.

After creation, record the **Application (client) ID** — this is the `mobileClientId` MAUI's `PublicClientApplicationBuilder.Create(...)` will use.

### Step 3 — Grant API permission

Still on the new `<mobile-app-registration>` app reg, **API permissions** → **Add a permission** → **APIs my organization uses** → search by the sign-in app registration's client ID GUID (the value used for `-authClientId` in `deploy.ps1`) → select it → **Delegated permissions** → tick `access_as_user` → **Add permissions**.

(Searching by clientId hits more reliably than searching by display name — some portal builds don't index display names on this tab.)

(The **My APIs** tab only shows apps the signed-in user *owns* — if you didn't run `deploy.ps1` from the same identity, `<sign-in-app-registration>` won't appear there. **APIs my organization uses** lists every API visible in the tenant regardless of ownership, and is the right tab for this step.)

If `<sign-in-app-registration>` doesn't appear under **APIs my organization uses** either, the scope from Step 1 didn't fully save — go back and verify (Step 1.4 above).

If your tenant requires admin consent for delegated scopes, click **Grant admin consent for `<tenant>`**.

### Step 4 — Redirect URI

The native redirect URI is `msauth://com.thelibrary.mobile/<raw-base64-sha1-of-keystore>`. The signature hash is per-keystore — each developer's debug keystore generates a different value, and the eventual release-signing keystore will differ again. Recompute whenever you change machines or signing keys.

**Use the raw base64 form (literal `+` and `=`), NOT URL-encoded** — this matches Microsoft's official Xamarin Android sample, and Android's intent-filter path-matching URL-decodes the incoming intent data before comparing against `android:path`, so the raw form is what actually matches at runtime. AAD's portal also accepts the literal `+` / `=` characters in registered redirect URIs.

**To compute the hash for the current build's keystore:**

```powershell
$jdk = (Get-ChildItem "$env:ProgramFiles\Microsoft\jdk-*" -Directory | Select-Object -First 1).FullName
$apk = ".\BookTracker.Mobile\bin\Debug\net10.0-android\com.thelibrary.mobile-Signed.apk"

# 1. Extract the SHA-1 fingerprint of the cert that signed the APK.
& "$jdk\bin\keytool.exe" -printcert -jarfile $apk |
    Select-String 'SHA1' |
    ForEach-Object { ($_ -split ':\s+')[1] }

# 2. Convert the colon-separated hex to raw base64.
# Set $hex to the SHA-1 printed above, without colons (Drew supplies it from his keystore).
$hex = '<sha1-hex-from-step-1>'
$bytes = [byte[]]::new($hex.Length / 2)
for ($i = 0; $i -lt $hex.Length; $i += 2) {
    $bytes[$i/2] = [Convert]::ToByte($hex.Substring($i, 2), 16)
}
$b64 = [Convert]::ToBase64String($bytes)
Write-Output "msauth://com.thelibrary.mobile/$b64"
```

**Then update three places to match:**

1. **The mobile app registration (`<mobile-app-registration>`)** → Authentication → Add a platform. The portal has two tiles that both work but differ in UX:
   - **Android (dedicated)** — recommended on the current portal. Asks for **Package name** (`com.thelibrary.mobile`) and **Signature hash** (the raw base64 from the recipe above) as separate fields. AAD constructs the `msauth://...` URI for you. Cleaner — no room for typos in the URI itself.
   - **Mobile and desktop applications (generic)** — older path. Custom redirect URIs → paste the full `msauth://com.thelibrary.mobile/<raw-base64-hash>` value.
   - Note on the new portal: if you later go back to **Edit** the URI you added via either path, the editor now shows it broken down into Package name + Signature hash rather than the original URI string. Same URL underneath; only the editor differs.
2. **`BookTracker.Mobile/Platforms/Android/AndroidManifest.xml`** — the `android:path` value on the `BrowserTabActivity` intent-filter (raw base64, no URL encoding).
3. **`BookTracker.Mobile/Services/AuthService.cs`** — the `WithRedirectUri` call (same raw form).

If any of the three diverge, sign-in fails with `redirect_uri_mismatch` from AAD or hangs on the "Are you trying to sign in to …?" prompt (naming the mobile app registration) with no return to the app (intent-filter doesn't match). The symptom tells you which one's out of sync.

When swapping dev machines or moving to a CI/release keystore, repeat this step. The hash currently in `AndroidManifest.xml` and `AuthService.cs` is for Drew's dev-machine debug keystore.

### Step 5 — Validate end-to-end (smoke test)

Once steps 1–3 are done, you can verify the API accepts a bearer token from a non-browser caller without the MAUI app:

```powershell
# Acquire an access token for the API scope. The first run prompts
# for sign-in via az's interactive flow; later runs use cached creds.
$token = az account get-access-token `
    --resource "api://<authClientId>" `
    --query accessToken -o tsv

# Call the API. Easy Auth validates the bearer; if everything is
# wired correctly you get the JSON snapshot.
curl -H "Authorization: Bearer $token" `
    https://<app>.azurewebsites.net/api/catalog-snapshot | ConvertFrom-Json `
    | Select-Object Version, SyncedAt, @{n='Books';e={$_.Books.Count}}
```

A 401 means the token's `aud` doesn't match `validation.allowedAudiences` — confirm step 1's Application ID URI matches `api://<authClientId>`. A 200 with valid JSON means the Easy Auth path is ready for MAUI.

**If `az account get-access-token` fails with `AADSTS65001: consent_required`** — expected, az CLI hasn't been pre-authorized to call this custom API. Two paths:

- **Pre-authorize az CLI** (one portal click, makes the smoke work ever after). `<sign-in-app-registration>` → Expose an API → **Authorized client applications** → **Add a client application** → Client ID `04b07795-8ddb-461a-bbee-02f9e1bf7b46` (Microsoft Azure CLI) → tick `access_as_user` → Save. Re-run the `az account get-access-token` command.
- **Skip step 5 entirely.** The real smoke is Bookshelf's `MSAL.AcquireTokenInteractive(...)` sign-in — if MAUI sign-in works, the auth chain is correct end-to-end. CLI smoke is a nice-to-have, not a gate.
