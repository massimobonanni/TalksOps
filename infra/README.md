# TalksOps infrastructure

The AZD project provisions a subscription-scoped Bicep deployment in `infra/main.bicep`. It automatically creates `rg-<AZURE_PROJECT_NAME>`, using the resource group prefix from `abbreviations.json`, without asking the user to select an existing resource group. Resource names use the project name and a deterministic suffix, not the AZD environment name. The parameter file supplies `AZURE_ENV_NAME` only as the `azd-env-name` discovery tag through `resourceTags`. Repeated deployments of the same project name in the same subscription reuse the same resources; use distinct project names to isolate environments. All modules deploy into this group. It creates separate Linux App Services for the Blazor Server BFF and the public Vote site on one shared App Service plan, a .NET 10 Flex Consumption Function App, separate StorageV2 accounts for application data (`datastore`) and Functions host/deployment data (`funcstore`), a Key Vault, and workspace-based Application Insights.

## Modules and access

- `modules/storage.bicep` creates the application data storage account and the `TalksOps`, `TokensConsumption`, and `SessionsFeedback` tables. Shared-key access is disabled.
- `modules/foundry.bicep` creates the Microsoft Foundry account and `c4pextraction` project, with a `gpt-4.1-nano` Global Standard deployment. The Function identity receives Foundry User at project scope for inference.
- `modules/backend.bicep` creates a separate Functions storage account and private deployment package container, then creates the .NET isolated 10 Flex Consumption app and grants its identity Storage Blob Data Owner on that account. `AzureWebJobsStorage__accountName` and deployment storage point to this account; both use the Function App's system-assigned managed identity. The backend module completes this role assignment before the Key Vault module reads the host key.
- `modules/frontend.bicep` creates the speaker and Vote Linux App Services on the same plan. The speaker app uses Key Vault references for authentication and the Function key; its `Feedback:PublicBaseUrl` is the Vote app's default HTTPS host. The Vote app receives the Function endpoint without a Function key.
- `modules/keyvault.bicep` creates the RBAC-mode Key Vault and the `function-api-key` secret. It reads the generated default host key from the Function App with the ARM `listKeys` function and writes that value directly to the vault; the key is not a Bicep output or parameter.
- `modules/monitoring.bicep` creates Log Analytics and workspace-based Application Insights.
- `modules/identity.bicep` grants the Function identity Storage Table Data Contributor separately on the `TalksOps`, `TokensConsumption`, and `SessionsFeedback` tables in `datastore`, and grants the Web identity Key Vault Secrets User. The Web identity receives no application-table permissions. Host-storage access belongs to the backend module so host-key retrieval does not block the role assignment it needs. No Queue role is assigned because the current Functions app has no queue binding; add one only if a future trigger or binding requires it. The Key Vault module grants the AZD deployment principal Key Vault Secrets Officer so Bicep can create the Function-key secret and the post-provision hook can add the web client secret.

The web app registration is tenant-scoped and therefore handled by the AZD `postprovision` hook, not the resource-group Bicep deployment. The hook creates or updates a `PersonalMicrosoftAccount` registration for personal Microsoft accounts only, matching the frontend's `consumers` authority, its service principal, and the production `/signin-oidc` redirect URI. It creates a two-year client credential only if `web-client-secret` is not already present, stores that credential in Key Vault, and configures App Service with a Key Vault reference. The Function key is created by the Functions resource provider and copied into Key Vault by Bicep during provisioning. Neither secret is a Bicep parameter or output.

## Application data partitions

Events and session proposals plus feedback settings share the `TalksOps` table in the application data storage account. Model-call token usage is kept in a separate `TokensConsumption` table, and submissions are stored in `SessionsFeedback`:

| Record | Partition key | Row key |
| --- | --- | --- |
| Event | `events\|{ownerId}` | Event GUID in `N` format (32 hexadecimal digits, no hyphens) |
| Session proposal | `sessions\|{eventId:N}` | Proposal GUID in `N` format |
| Token consumption | Escaped user ID | Unique GUID in `N` format |
| Feedback settings | `feedbacksettings\|{sessionId:N}` | Session GUID in `N` format |
| Session feedback | `feedback\|{sessionId:N}` | Unique feedback GUID in `N` format |

Token-consumption rows store the user ID, UTC timestamp, Foundry deployment, optional input/output token counts, and source CFP URL. Feedback settings store the UTC validity interval, selected time-zone ID, and an internal event reference; feedback rows store votes, optional comment, server timestamp, and request metadata. The existing event/session import/export format includes only settings interval/time zone and feedback votes/comment/timestamp, remapping IDs on import and excluding the internal reference and request metadata. Queries, ownership checks, updates, and cascading proposal deletion for events and proposals use their listed partition keys. Session proposals also retain their `OwnerId` property for owner filtering. The Function identity's Table Data Contributor role is limited to the three application tables.

The `feedbackTableName` parameter defaults to `SessionsFeedback`; it is passed from the top-level Bicep module to storage provisioning, Function configuration, and the Function-only role assignment. `STORAGE_FEEDBACK_TABLE_NAME` and `FEEDBACK_PUBLIC_BASE_URL` are nonsecret deployment outputs. The latter is also injected into the speaker Web App as `Feedback:PublicBaseUrl` and is derived from the Vote App Service's default HTTPS host. It is an output only; an existing AZD environment value cannot override it during provisioning. No Function key or storage secret is exposed by these outputs.

Session-level **Export Feedback** and **Import Feedback** reuse the existing Web/Functions services and `SessionsFeedback` table; no additional infrastructure, deployment settings, or role assignments are required. Imports append rows with new IDs and empty request metadata, preserving supplied timestamps or using the server's UTC import time for omitted/null values, without modifying collection settings. The import endpoint uses the same Function-key and speaker-ownership checks as other management operations. See the [Web workflow](../src/TalksOps.Web/README.md#session-feedback-management) and [feedback import API](../src/TalksOps.Functions/README.md#import-feedback).


## Prerequisites

- .NET 10 SDK, Azure CLI, Azure Developer CLI, and Bicep CLI.
- An Azure subscription and region in which the selected App Service, Flex Consumption, Storage, Key Vault, and monitoring resources are available.
- The selected region must support the Microsoft Foundry account and `gpt-4.1-nano` Global Standard deployment. Model availability does not guarantee subscription quota or deployment capacity; check both for the target subscription before provisioning.
- AZD permissions to deploy at subscription scope, create the resource group, and create its resources and role assignments. The deployment identity is granted Key Vault Secrets Officer on the new vault by Bicep.
- Microsoft Graph permission to create, update, and delete applications and service principals in the selected Entra tenant. Tenant policy may require administrator approval. The application accepts personal Microsoft accounts; it is not an App Service Easy Auth configuration.
- The deployer must be able to create and delete service principals and manage application credentials through Microsoft Graph. Client credentials expire after two years; rotate the Key Vault secret and app registration credential before expiry.
- Before provisioning, set the object ID and type of the identity that runs AZD. This identity must be allowed to create role assignments and will receive Key Vault Secrets Officer on the new vault:

```powershell
azd env set AZURE_PRINCIPAL_ID (az ad signed-in-user show --query id --output tsv)
azd env set AZURE_PRINCIPAL_TYPE User
```

## Provision and deploy

No Azure environment is selected or deployed by this repository change. Choose the tenant, subscription, region, and environment before running any cloud-changing command:

```powershell
az login
azd auth login
azd env new talksops-dev
azd env set AZURE_PROJECT_NAME talksops-dev
azd env set AZURE_SUBSCRIPTION_ID <subscription-id>
azd env set AZURE_LOCATION <azure-region>
azd up -e talksops-dev
```

`AZURE_WEB_PLAN_SKU` selects the Linux App Service plan SKU for the web app and defaults to `B1`. Set it before provisioning to choose another SKU, for example `azd env set AZURE_WEB_PLAN_SKU F1`; examples also include `S1` and `P1v3`. Free and Shared tiers run without Always On. SKU availability depends on the selected Azure region.

AI event extraction is disabled by default through the `aiExtractionEnabled` Bicep parameter. Enable it explicitly only after Foundry access and model capacity are ready. The backend rate limit defaults to one extraction request per user per 60-second window and can be configured with `eventExtractionRateLimitPermitLimit` and `eventExtractionRateLimitWindowSeconds`; it is per Function App instance, so scale-out increases the aggregate allowance.

### AZD lifecycle hooks

After Bicep provisions the Azure resources, the `postprovision` hook runs `configure-identity.ps1` on Windows or `configure-identity.sh` on POSIX. It uses the `AZURE_AD_APP_DISPLAY_NAME` output to create or update the tenant-scoped app registration for personal Microsoft accounts, configure the `/signin-oidc` redirect URI, and ensure its service principal exists. It saves the registration's nonsecret client ID as `AZURE_AD_APP_CLIENT_ID` in the AZD environment so the teardown hook can still identify it after Bicep outputs are gone. If the `web-client-secret` Key Vault secret is missing, the hook creates a client credential and stores it there; it then configures the Web App to use the Key Vault reference. The credential itself is not printed or stored in AZD outputs. This hook runs before the API and web app are deployed, so the login settings are ready when the frontend starts.

The hook uses the current Azure CLI identity for Microsoft Graph and Key Vault operations. It must have the Graph permissions described under Prerequisites and Key Vault Secrets Officer access to the provisioned vault. If Graph permissions or Key Vault RBAC have not propagated, address the reported prerequisite and rerun the relevant hook; do not paste secrets into AZD outputs or source files.

When `azd down` removes an environment, the `postdown` hook runs `remove-identity.ps1` on Windows or `remove-identity.sh` on POSIX. Since the app registration is tenant-scoped and is not managed by Bicep, this hook deletes its service principal and app registration using the saved `AZURE_AD_APP_CLIENT_ID`. For environments provisioned before that value was saved, it can fall back to the `AZURE_AD_APP_DISPLAY_NAME` output or locate the app by the `TalksOps-${AZURE_ENV_NAME}-` prefix. It does nothing if the registration is already absent and refuses to delete if multiple registrations match. The teardown identity therefore also needs Microsoft Graph permission to delete applications and service principals.

For a provisioning-only review, run `azd provision -e talksops-dev` after choosing the environment and confirming the target subscription, tenant, and region. A `what-if` or a real provisioning operation is intentionally not run as part of local implementation.

## Local validation and cleanup

```powershell
az bicep build --file infra/main.bicep
azd package
```

Review the deployment plan and outputs before provisioning. `API_ENDPOINT_URL`, `WEB_ENDPOINT_URL`, resource names, and the app-registration display name are nonsecret outputs. `.azure/`, local Function settings, Terraform state, and plan files are ignored by Git.

Remove an environment only after confirming its resource group and data-retention requirements. The `postdown` hook also deletes the tenant-scoped frontend app registration and its service principal, identified by the environment's unique `AZURE_AD_APP_DISPLAY_NAME` output. It is a no-op if the registration is already absent and refuses to proceed if multiple registrations match:

```powershell
azd down -e talksops-dev
```

## Known deployment boundary

Entra app registrations are tenant objects, while the subscription-scoped Bicep entry point creates a resource group and deploys the application modules at resource group scope. The hook deliberately keeps these operations separate. Validate Graph consent, tenant policy, AZD hook behavior, and Key Vault RBAC in a disposable environment before adopting this automation in a production tenant. The shared Function key remains an application credential: possession of it allows callers to assert a different payload user ID, as documented in the root README.