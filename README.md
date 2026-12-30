![TalksOps](src/TalksOps.Web/wwwroot/images/TalksOps-logo.svg)

TalksOps is a .NET 10 application for managing speaking events, session proposals, and an annual calendar. Its projects separate the domain and services, Azure Tables persistence, the REST client and Functions API, the AI extraction implementation, the server-side Blazor application, and the initial Razor Pages feedback site.

## Features

- Manage events with dates, location, optional multiline notes, official and call-for-papers URLs, CFP deadlines, and named costs. Notes appear in search results and calendar event details when present.
- Track session proposals per event, including abstracts, notes, submission dates, and lifecycle status.
- View events and proposal status in an annual calendar, with on-demand event and proposal details.
- Review a private annual Feedback calendar for the signed-in speaker's sessions with responses. Sessions appear only in the year and month their event starts, including imported feedback without settings. Each card shows total responses, responses with a non-blank comment, and session and speaker averages across all responses, displayed to one decimal out of 10; its icon opens session feedback management.
- Review a private annual [Cost Management calendar](src/TalksOps.Web/README.md#annual-cost-management-calendar) for the signed-in speaker's events with recorded costs. The chart shows one equal-width stacked bar per event, and the **Summary** below it shows annual totals by category and overall. Each event appears once in its start month with its full date range. Zero-value entries remain visible, and amounts are rounded to two decimal places without a currency symbol or code.
- Configure feedback periods for sessions, share participant feedback links and QR codes, and review received ratings/comments. **Export Feedback** saves a JSON array containing `sessionRating`, `speakerRating`, `comment`, and `timestamp`, without identifiers or participant request metadata. **Import Feedback** accepts that same array from a JSON file (maximum 10 MB) and adds entries to the selected session with their original timestamps and new IDs, without changing settings or existing feedback. Missing or null timestamps are set to the server's current UTC time at import. Import is available outside the collection period and without configured settings; importing the same file again adds duplicates.
- Collect anonymous session and speaker ratings through the separate `TalksOps.Vote` Razor Pages site. It has no login or speaker routes and calls the existing Functions endpoints server-side; the API controls the voting window and only an accepted `201` results in a confirmation. Its shared GET/POST limiter allows 60 requests per minute per IP observed by each Function instance. Since Vote calls the API server-side, the Function observes Vote's outbound address rather than the participant's address.
- Import and export events, including optional event notes, proposals, feedback settings, and received feedback as version 1 JSON. Exports and the downloadable template omit event, session, and feedback IDs. Exports can be date-filtered; imports are additive and generate new IDs for records assigned to the current user. Older files without event notes or containing IDs remain supported; those IDs are ignored.
- Optionally extract event details from a public call-for-papers page. The AI-assisted workflow fetches and cleans the page, asks a Microsoft Foundry model for structured event fields, and opens an editable, unsaved draft. The user reviews and saves it through the normal event workflow. Extraction is disabled by default and requires both UI enablement and backend Foundry configuration; requests are rate-limited per user and Function App instance.

## Documentation

- [Source code guide and class diagrams](src/README.md)
- [Infrastructure, architecture, and provisioning guide](infra/README.md)
- [Core domain and business services](src/TalksOps.Core/README.md)
- [AI event extraction](src/TalksOps.AI/README.md)
- [REST contracts and HTTP client](src/TalksOps.ApiClient/README.md)
- [Azure Tables persistence](src/TalksOps.Storage/README.md)
- [Functions API](src/TalksOps.Functions/README.md)
- [Blazor Server web application](src/TalksOps.Web/README.md)
- [Public Razor Pages feedback site](src/TalksOps.Vote/README.md)

## Deploy with Azure Developer CLI

Install a current stable version of the [Azure Developer CLI (`azd`)](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd) before deploying. This repository does not pin a minimum version; confirm the installed version with `azd version`. You also need the .NET 10 SDK, Azure CLI, Bicep CLI, and PowerShell 7 (`pwsh`) on Windows or a POSIX shell (`sh`) on Linux/macOS for the packaging hook; see the [infrastructure guide](infra/README.md) for Azure permissions and other prerequisites.

Sign in, create an AZD environment, and set its required values. `AZURE_ENV_NAME` is set by `azd env new`; the deployment identity must be allowed to create role assignments.

```powershell
az login
azd auth login
azd env new talksops-dev
azd env set AZURE_PROJECT_NAME talksops-dev
azd env set AZURE_SUBSCRIPTION_ID <subscription-id>
azd env set AZURE_LOCATION <azure-region>
```

Required environment values are `AZURE_ENV_NAME` (created with the environment), `AZURE_PROJECT_NAME`, `AZURE_SUBSCRIPTION_ID`, `AZURE_LOCATION`, and `AZURE_PRINCIPAL_ID` (the deployment identity's object ID).

The `api`, `vote`, and `web` services are declared in `azure.yaml`. Bicep provisions the Vote and speaker Web Apps on the same Linux App Service plan. For the Vote cutover, deploy and verify Vote before deploying Web; do not use `azd up`, which can deploy all services in one operation. For a new environment, deploy the API after provisioning if it is not already running:

```powershell
azd provision -e talksops-dev
azd package --all -e talksops-dev --output-path .\.artifacts\packages
azd deploy api -e talksops-dev --from-package <api-zip-path>
azd deploy vote -e talksops-dev --from-package <vote-zip-path>
# Smoke-test Vote before proceeding.
azd deploy web -e talksops-dev --from-package <web-zip-path>
```

Replace the ZIP placeholders with the corresponding paths printed by `azd package`. Deploying those packages preserves their shared version without rebuilding.

The Vote URL uses the Azure-provided HTTPS hostname and `/{sessionId}`. Old speaker-site feedback URLs return 404 without redirect and previously distributed QR codes must be regenerated. See the [ordered smoke test and cutover procedure](infra/README.md#ordered-vote-smoke-test-and-web-cutover) for endpoint checks and the concurrent test of the existing rate limit.

To remove the environment, including its Azure resources and tenant app registration, run:

```powershell
azd down -e talksops-dev
```

This teardown deletes the provisioned data as well. Review the target subscription and data-retention requirements first. For the full deployment lifecycle, hook behavior, and required permissions, see the [infrastructure guide](infra/README.md).

### Package versions

The global `prepackage` hook selects `scripts/azd/set-package-version.ps1` with [PowerShell 7 (`pwsh`)](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) on Windows and `scripts/azd/set-package-version.sh` with the standard POSIX shell and utilities (`date`, `awk`, and `sed`) on Linux/macOS. PowerShell is not required on POSIX. Both scripts reserve one version per packaging invocation and AZD environment, shared by every service and referenced solution library built during that invocation. They do not create commits or modify tracked version files.

Versions use `<major>.YYMM.DD.<revision>`, for example `1.2612.30.2`. The date is UTC and the revision starts at `1` each day. Set the optional major version with:

```powershell
azd env set MAJOR_VERSION 2 -e talksops-dev
azd package --all -e talksops-dev
```

`MAJOR_VERSION` defaults to `1` when unset and must be an integer from `0` to `65534`. AZD stores `PACKAGE_DATE` (`yyyyMMdd`) and `PACKAGE_REVISION` in the selected environment; these are managed by the hook and should not be edited or reset manually. The revision is reserved before building, so failed packages leave gaps rather than reusing a version. Invalid state, a date in the future, a failed AZD update, or exceeding revision `65534` stops packaging.

**Serialize packaging for each environment.** AZD environment updates do not provide an atomic counter across concurrent invocations. Separate environments have independent sequences and can produce the same version. A separate service-packaging invocation reserves a new revision; use `azd package --all` when all services must share one version.

The generated MSBuild properties live in the already ignored `.azure/<environment>/package-version.props`. Release builds with `AZURE_ENV_NAME` set import only that environment's properties; a missing file fails the build. Normal Debug builds, and builds without `AZURE_ENV_NAME`, retain the development version (`1.0.0-dev` in the footer). Unset `AZURE_ENV_NAME` when making a local Release build that should not reuse the environment's last reserved version.

`AssemblyVersion`, `FileVersion`, and `Version` use numeric components (for example `1.2701.5.2`). `InformationalVersion` preserves the two-digit day (`1.2701.05.2`) and is displayed next to the repository link in the Web footer. These versions identify deployment artifacts, not strictly three-component SemVer NuGet packages.

Run the hook's regression tests without changing a real AZD environment. On Windows:

```powershell
pwsh -NoProfile -File .\tests\scripts\PackageVersion.Tests.ps1
```

On Linux/macOS:

```sh
sh ./tests/scripts/PackageVersion.Tests.sh
```

## Architecture

```mermaid
flowchart LR
    subgraph SharedPlan[Shared Linux App Service plan]
        Vote["TalksOps.Vote<br/>Razor Pages<br/>/{sessionId}"]
        Web[TalksOps.Web<br/>Blazor Server BFF]
    end
    Participant[Participant browser]
    Speaker[Speaker browser]
    Identity[Microsoft identity platform]
    Api[TalksOps.Functions<br/>HTTP API]
    Core[TalksOps.Core<br/>Domain and application services]
    Storage[TalksOps.Storage<br/>Azure Tables repositories]
    Tables[(Application Azure Tables<br/>TalksOps, TokensConsumption, SessionsFeedback)]
    AI[TalksOps.AI<br/>Extraction service]
    Page[Public CFP page]
    Foundry[Microsoft Foundry<br/>gpt-4.1-nano]
    Vault[Key Vault]
    FunctionStorage[(Separate Functions storage account)]
    Insights[Application Insights]

    Participant -->|HTTPS; no sign-in| Vote
    Speaker -->|HTTPS| Web
    Web -->|OpenID Connect| Identity
    Web -->|Authenticated speaker calls; Function key server-side| Api
    Vote -->|Server-side anonymous GET/POST<br/>no Function key| Api
    Api --> Core
    Core --> Storage
    Storage -->|Function managed identity| Tables
    Api -->|POST /api/events/extract| AI
    AI -->|HTTPS fetch and cleaned page content| Page
    AI -->|Model request<br/>Function managed identity| Foundry
    Api -.->|Structured fields for an unsaved draft| Web
    Vault -->|Key Vault references: Function key and web secret| Web
    Api -->|Host and deployment package state| FunctionStorage
    Web -.-> Insights
    Api -.-> Insights
```

The Web app is the authenticated backend-for-frontend: it keeps the Function key server-side and derives the user ID from the signed-in principal. The public Vote app is a separate, unauthenticated Razor Pages site on the same App Service plan; the browser talks only to Vote, which calls the anonymous feedback endpoints server-side. Those endpoints return `404` when a session is unavailable, do not cache responses, and share the existing in-memory limit of 60 requests per minute for each IP observed by each Function instance. Because the Function sees Vote's outbound connection, this IP is not the participant's original IP. The Functions API handles event, proposal, calendar, import/export, and speaker feedback-management requests through Core services; Storage persists application data in Azure Tables. The private Feedback and Cost Management calendars return only the signed-in speaker's qualifying data; Vote only collects feedback during the configured availability window and does not expose summaries. For AI extraction, the API delegates to the separate `TalksOps.AI` project, which retrieves a public CFP page and calls the configured Foundry deployment. Extracted fields return to the Web app as a draft and are not persisted until the user saves the event. Successful model calls also write token usage metadata to the separate `TokensConsumption` table; this telemetry is best effort and never blocks extraction.

## Functions API security and configuration

Speaker-facing HTTP-triggered Functions require a Function key. The private annual cost calendar at `GET /api/calendar/costs` selects events by the authenticated speaker's owner ID, start year, and presence of at least one cost entry; its `userId` is supplied by the Web backend-for-frontend, not editable browser data. The participant routes `GET` and `POST /api/feedback/{sessionId}` are intentionally anonymous and called server-side by Vote; the Function key is never sent to Vote or browser code and is not published as an infrastructure output. These routes set `Cache-Control: no-store`; their shared fixed-window limiter allows exactly 60 requests per minute for each IP observed by each Function instance, across reads and submissions, and returns `429` with `Retry-After` when available. With Vote in front, the observed IP is its outbound address. Configure the Functions host with `StorageUri` set to the Azure Table service endpoint, `StorageTableName` for events and proposals, `StorageTokensConsumptionTableName` for token usage (defaults to `TokensConsumption`), and `StorageFeedbackTableName` for feedback (defaults to `SessionsFeedback`). The Function App uses its managed identity through `DefaultAzureCredential` to access all three tables. Events, proposals, and feedback settings share `TalksOps`; events use `events|{ownerId}` partition keys, proposals use `sessions|{eventId}` and settings use `feedbacksettings|{sessionId}`. Token records are stored separately in `TokensConsumption`, partitioned by escaped user ID and keyed by a unique GUID. Anonymous submissions are stored in the separate `SessionsFeedback` table.

### Local Functions development

Install Azure Functions Core Tools v4 and Azurite, then start Azurite with its Blob, Queue, and Table services enabled. The Functions project's `local.settings.json` uses these values:

```json
{
	"IsEncrypted": false,
	"Values": {
		"AzureWebJobsStorage": "UseDevelopmentStorage=true",
		"FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
		"StorageTableName": "TalksOps",
		"StorageTokensConsumptionTableName": "TokensConsumption",
		"StorageFeedbackTableName": "SessionsFeedback",
		"StorageConnectionString": "UseDevelopmentStorage=true"
	}
}
```

From `src/TalksOps.Functions`, run `dotnet run`. When `StorageConnectionString` is configured, the application uses shared-key authentication and creates all three application tables if they do not exist. Azurite must be running before the Functions start. The standard development connection string uses the Table endpoint at `http://127.0.0.1:10002/devstoreaccount1`; use a custom connection string if your emulator has different endpoints.

Each `TokensConsumption` row records the user ID, UTC model-call timestamp, deployment name, optional input/output token counts, and CFP URL. A successful Foundry response is recorded before parsing, so malformed model output still has usage telemetry. A persistence failure is logged and extraction continues; failed model calls do not create a record.

`StorageConnectionString` takes precedence over `StorageUri`. Leave it unset in Azure to retain `DefaultAzureCredential` authentication. Do not commit connection strings containing real account keys.

The API receives the user owner key in its request envelope or query string (the member remains named `UserId`). The authenticated Blazor Server application populates it from the signed-in principal's login username (`preferred_username`, then `upn`/mapped UPN), trimmed and lowercased, never from editable form data or a display name. Events use `events|{username}` with reserved table-key characters escaped. Existing subject-based data requires [migration](src/TalksOps.Storage/README.md#username-ownership-migration). Usernames can change or be reassigned and are not necessarily unique across tenants/providers; this scheme requires a trusted, unique, non-recycled username namespace. Use an account mapping based on `(tid, oid)` when immutable tenant-scoped ownership is required. The Function key is a shared application credential, not per-user authentication: anyone who obtains it can submit a different user owner key and potentially act as that user. Stronger caller identity binding requires API token validation or another per-user authentication mechanism.
