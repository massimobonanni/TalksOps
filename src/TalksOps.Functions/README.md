# TalksOps.Functions

`TalksOps.Functions` is the .NET 10 isolated-worker HTTP API. It validates incoming request shapes, initializes a per-invocation user context for speaker operations, delegates business rules to `TalksOps.Core`, and maps domain records to `TalksOps.ApiClient` contracts. HTTP triggers use Function-level authorization except the anonymous participant feedback endpoints.

## Package version

The API assembly and its referenced solution libraries receive the shared `<major>.YYMM.DD.<revision>` version during AZD packaging. The major defaults to `1`, and the UTC daily revision is maintained per AZD environment. Package all services together with `azd package --all -e <environment>` when their versions must match, then deploy the API ZIP with `azd deploy api -e <environment> --from-package <api-zip-path>`.

The hook uses PowerShell 7 on Windows and `sh` on Linux/macOS, does not create commits, and requires serialized packaging per environment. See [package versioning](../../README.md#package-versions) for configuration and local-build behavior, and the [ordered deployment procedure](../../infra/README.md#ordered-vote-smoke-test-and-web-cutover) before deploying.

## Class diagram

```mermaid
classDiagram
    class EventsFunctions {
        +SearchEvents(request, cancellationToken)
        +GetEvent(request, eventId, cancellationToken)
        +CreateEvent(request, cancellationToken)
        +UpdateEvent(request, eventId, cancellationToken)
        +DeleteEvent(request, eventId, cancellationToken)
        +ListProposals(request, eventId, cancellationToken)
        +GetProposal(request, eventId, proposalId, cancellationToken)
        +CreateProposal(request, eventId, cancellationToken)
        +UpdateProposal(request, eventId, proposalId, cancellationToken)
        +ChangeProposalStatus(request, eventId, proposalId, cancellationToken)
        +DeleteProposal(request, eventId, proposalId, cancellationToken)
    }
    class CalendarFunction {
        +GetCalendar(request, cancellationToken)
        +GetFeedbackCalendar(request, cancellationToken)
        +GetCostCalendar(request, cancellationToken)
    }
    class FeedbackFunctions {
        +GetFeedbackSettings(request, eventId, proposalId, cancellationToken)
        +SaveFeedbackSettings(request, eventId, proposalId, cancellationToken)
        +ListFeedback(request, eventId, proposalId, cancellationToken)
        +ImportFeedback(request, eventId, proposalId, cancellationToken)
        +GetPublicFeedback(request, sessionId, cancellationToken)
        +SubmitFeedback(request, sessionId, cancellationToken)
    }
    class RequestCurrentUserContext {
        +string UserId
        +TryInitialize(value) bool
    }
    class ICurrentUserContext {
        <<interface>>
        +string UserId
    }
    class IEventService {
        <<interface>>
    }
    class ISessionProposalService {
        <<interface>>
    }
    class IFeedbackService {
        <<interface>>
    }
    class EventService
    class SessionProposalService
    class IEventRepository
    class ISessionProposalRepository
    class ITokensConsumptionRepository
    class AzureTableEventRepository
    class AzureTableSessionProposalRepository
    class AzureTableTokensConsumptionRepository
    class AzureTableStorageFeedbackService
    class ApiRequest~T~
    class EventDto
    class SessionProposalDto
    class CalendarEventDto
    class CostCalendarItemDto
    class FeedbackSettingsDto
    class SessionFeedbackDto
    class ImportFeedbackEntryDto
    class ImportFeedbackResultDto
    class PublicFeedbackDto
    class SubmitFeedbackRequest

    RequestCurrentUserContext ..|> ICurrentUserContext
    EventsFunctions --> RequestCurrentUserContext
    CalendarFunction --> RequestCurrentUserContext
    FeedbackFunctions --> RequestCurrentUserContext
    EventsFunctions --> IEventService
    EventsFunctions --> ISessionProposalService
    CalendarFunction --> IEventService
    CalendarFunction --> ISessionProposalService
    FeedbackFunctions --> IFeedbackService
    FeedbackFunctions --> IEventService : ownership check
    FeedbackFunctions --> ISessionProposalService : ownership check
    EventService ..|> IEventService
    SessionProposalService ..|> ISessionProposalService
    EventService --> IEventRepository
    SessionProposalService --> ISessionProposalRepository
    AzureTableEventRepository ..|> IEventRepository
    AzureTableSessionProposalRepository ..|> ISessionProposalRepository
    AzureTableTokensConsumptionRepository ..|> ITokensConsumptionRepository
    AzureTableStorageFeedbackService ..|> IFeedbackService
    EventsFunctions ..> ApiRequest : request envelope
    EventsFunctions ..> EventDto : response
    EventsFunctions ..> SessionProposalDto : response
    CalendarFunction ..> CalendarEventDto : response
    CalendarFunction ..> CostCalendarItemDto : response
    FeedbackFunctions ..> FeedbackSettingsDto : speaker response
    FeedbackFunctions ..> SessionFeedbackDto : speaker response
    FeedbackFunctions ..> ImportFeedbackEntryDto : speaker import request
    FeedbackFunctions ..> ImportFeedbackResultDto : speaker import response
    FeedbackFunctions ..> PublicFeedbackDto : anonymous response
    FeedbackFunctions ..> SubmitFeedbackRequest : anonymous request
```

## Classes and members

| Type | Members and behavior |
| --- | --- |
| `EventsFunctions` | Constructor injects `IEventService`, `ISessionProposalService`, and `RequestCurrentUserContext`. Public trigger methods: `SearchEvents`, `GetEvent`, `CreateEvent`, `UpdateEvent`, `DeleteEvent`, `ListProposals`, `GetProposal`, `CreateProposal`, `UpdateProposal`, `ChangeProposalStatus`, and `DeleteProposal`. They implement event/proposal search and CRUD plus status changes. Event request/response mapping includes optional `Notes` and `CallForPapersDeadline`. Private helpers parse request envelopes and query integers, initialize query/body user IDs, convert request DTOs to domain records and domain records to DTOs, and create 400/409 results. |
| `CalendarFunction` | Injects the event/proposal and feedback services and request context. `GetCalendar` validates `userId` and year, pages through matching events, and returns each event with its proposal status list. `GetFeedbackCalendar` returns the current speaker's session summaries for events starting in that year. `GetCostCalendar` returns owned events with registered costs starting in that year. |
| `FeedbackFunctions` | Implements speaker-owned settings read/save, feedback listing, and additive feedback import, verifying event/proposal ownership through Core services. Import preserves supplied timestamps and assigns the server's UTC import time when timestamps are omitted/null. Its anonymous participant endpoints expose only the title while available and accept ratings/comment; they derive metadata from the request and apply a separate in-memory IP limiter. |
| `RequestCurrentUserContext` | Scoped implementation of `ICurrentUserContext`. `TryInitialize(string? value)` trims and stores a non-empty value; `UserId` throws `InvalidOperationException` until initialized. It has no public setter property. |
| `Program` (top-level statements) | Configures the isolated Functions worker, Application Insights, scoped Core services, feedback service and user context, plus Storage registrations and a separate anonymous feedback limiter. It requires `StorageTableName`; `StorageTokensConsumptionTableName` defaults to `TokensConsumption` and `StorageFeedbackTableName` to `SessionsFeedback`. A configured `StorageConnectionString` takes precedence over `StorageUri`. With a connection string, it creates all three tables if absent. |

There are no additional public data properties on the endpoint classes. Request/response records, including `ApiRequest<T>`, `EventDto`, `SessionProposalDto`, and `CalendarEventDto`, are documented in [TalksOps.ApiClient](../TalksOps.ApiClient/README.md).

## HTTP endpoints

The default Functions route prefix is `/api`. Every trigger in the following table requires Function-level authorization and therefore a Function key when the host enforces keys.

| Method and route | Purpose |
| --- | --- |
| `GET /api/events` | Search by optional `year`, `name`, `location`, `page`, and `pageSize`; returns `PagedResponse<EventDto>`. |
| `GET /api/events/{eventId}` | Get an event; returns 404 if absent. |
| `POST /api/events` | Create an event from an `ApiRequest<SaveEventRequest>` envelope. |
| `PUT /api/events/{eventId}` | Update an event. |
| `DELETE /api/events/{eventId}` | Delete an event and its proposals. |
| `GET /api/events/{eventId}/proposals` | List proposals for an owned event. |
| `GET /api/events/{eventId}/proposals/{proposalId}` | Get a proposal. |
| `POST /api/events/{eventId}/proposals` | Create a proposal from an `ApiRequest<SaveSessionProposalRequest>` envelope. |
| `PUT /api/events/{eventId}/proposals/{proposalId}` | Update proposal fields. |
| `PATCH /api/events/{eventId}/proposals/{proposalId}/status` | Change lifecycle status from an `ApiRequest<ChangeProposalStatusRequest>` envelope. |
| `DELETE /api/events/{eventId}/proposals/{proposalId}` | Delete a proposal. |
| `GET /api/calendar?year={year}` | Return calendar events and their proposal statuses for the year. |
| `GET /api/calendar/feedback?year={year}` | Return the owning speaker's annual session feedback summaries. |
| `GET /api/calendar/costs?year={year}&userId={userId}` | Return the owning speaker's annual event costs. |
| `GET /api/export` | Export events, sessions, feedback settings and feedback as version 1 JSON without internal IDs or request metadata; accepts optional `from` and `to` dates (`yyyy-MM-dd`). |
| `POST /api/import` | Add events, sessions, feedback settings and feedback from an `ApiRequest<EventsExportDocument>` envelope, generating new IDs. Older documents without event notes or feedback/settings, or containing IDs, remain accepted; supplied IDs are ignored. |

GET/DELETE operations take `userId` in the query string; write operations take it in the `ApiRequest<T>` body. The Web application derives this value from the authenticated principal. A Function key is a shared application credential, not user authentication: do not expose it or allow untrusted clients to choose another user's ID.

The feedback calendar requires a non-blank `userId` and a year from 1 through 9999; invalid values return 400. It returns an array, empty when no sessions qualify, containing only owned sessions with responses. Events are selected by their start year and grouped by their start month in Web, not by submission date or event overlap. Imported feedback is included even without settings, regardless of proposal status or collection window. Each summary contains response and non-blank comment counts and unrounded averages of all session and speaker ratings. It omits individual responses, comments, request metadata, and user identifiers. This private endpoint differs from the anonymous participant feedback endpoints below.

The import/export JSON format and example are documented in [TalksOps.Core](../TalksOps.Core/README.md#import-and-export).

### Cost calendar

The cost calendar requires a non-blank `userId` and a year from 1 through 9999; invalid values return 400 before searching. It returns a `CostCalendarItemDto` array (200), empty when no events qualify. Only events starting in the requested year with at least one cost entry are included; a zero-valued entry still qualifies. Events ending in a later year retain their full date range. Results are ordered by start date, event name (ordinal, case-insensitive), then event ID. Each item contains only event ID, title, dates, original cost names and decimal amounts, and `Event.TotalCosts`, without currency assumptions. All search pages are read before filtering, with no per-event detail, proposal, or feedback reads. Cancellation and search errors propagate rather than returning partial data. The existing event calendar continues to include events overlapping the year. A placeholder request is available in [CostCalendar.http](CostCalendar.http).

## Session feedback API

| Method and route | Authorization and response |
| --- | --- |
| `GET /api/events/{eventId}/proposals/{proposalId}/feedback/settings` | Function key and query `userId`; verifies event and proposal ownership, then returns `FeedbackSettingsDto` (200), or 404 when absent/not owned. |
| `PUT /api/events/{eventId}/proposals/{proposalId}/feedback/settings` | Function key and `ApiRequest<SaveFeedbackSettingsRequest>`; verifies ownership before saving, then returns settings (200). Invalid IDs, envelopes or periods return 400; not-owned/missing sessions return 404. |
| `GET /api/events/{eventId}/proposals/{proposalId}/feedback` | Function key and query `userId`; returns owning speaker's newest-first `SessionFeedbackDto[]` (200), including request metadata, or 404. Not restricted by the public validity window. |
| `POST /api/events/{eventId}/proposals/{proposalId}/feedback/import` | Function key and `ApiRequest<IReadOnlyList<ImportFeedbackEntryDto>>`; verifies ownership and appends feedback, returning `ImportFeedbackResultDto` (200). Invalid IDs, envelopes, or entries return 400; missing/not-owned sessions return 404; oversized requests return 413. |
| `GET /api/feedback/{sessionId}` | Anonymous, no user context; returns only `{"title":"...","available":true}` (200) during the configured window. |
| `POST /api/feedback/{sessionId}` | Anonymous, flat `SubmitFeedbackRequest` JSON containing only `sessionRating`, `speakerRating`, and optional `comment`; returns 201 with no body. |

Public GET and POST require no Function key, use the UTC server clock with inclusive start and exclusive end, and set `Cache-Control: no-store`. Missing settings, missing sessions/events, invalid session IDs, and closed windows all return an empty 404 without revealing session data. POST rechecks availability after reading and validating the body. Both required ratings must be integers from 1 to 10; missing/out-of-range ratings, malformed JSON, and comments longer than 4000 characters return 400. Bodies larger than 16384 bytes return 413, including requests without a declared content length.

A separate in-memory fixed-window limiter is shared by public GET and POST: exactly 60 requests per minute per connection IP observed by the Function, per Function App instance; exhaustion returns 429 and includes `Retry-After` when the limiter provides it. Scale-out increases the aggregate allowance. Errors with bodies use `ApiErrorDto`; unavailable responses intentionally contain no details. The limit, partition key, per-instance scope, and in-memory persistence are unchanged by the Vote site.

The public title lookup uses only `sessionId` at its boundary. Settings contain an internal `EventId` reference obtained during the authorized speaker save. Storage uses point reads to verify the session and parent event, without scanning partitions or reading `ICurrentUserContext`. This reference is never exposed in feedback DTOs. Legacy settings without it require an authorized re-save before public use.

IP and user-agent come from `HttpContext.Connection.RemoteIpAddress` and the HTTP `User-Agent` header. Client body fields for identity, IP, user-agent, GUID, timestamp or metadata are ignored. Forwarded headers are not trusted or processed by this feature; behind an unconfigured proxy, the recorded/rate-limited IP is the proxy's. A future trusted-proxy configuration must constrain known proxies before replacing the connection address.

Metadata is collected for feedback abuse diagnostics, stored with the feedback, and accessible only through the owner-checked speaker API. It is potentially personal data, not a participant identity. Retention duration and the participant privacy notice remain release prerequisites to be agreed; this step does not implement automatic retention. Do not expose Function keys in a browser. Speaker requests must originate from the trusted authenticated Web server, as for existing endpoints.

### Import feedback

The speaker import endpoint accepts the same entry fields as **Export Feedback**, wrapped in the normal authenticated request envelope:

```json
{
  "userId": "speaker@example.com",
  "payload": [
    {
      "sessionRating": 8,
      "speakerRating": 9,
      "comment": "Added manually."
    }
  ]
}
```

Success returns `200` with `{"feedbackImported":1}`. An empty `payload` array is valid and returns zero. Each entry requires integer ratings from 1 to 10, an optional comment of at most 4000 characters, and an optional `timestamp`. Supplied timestamps must be valid, non-default `DateTimeOffset` values and are preserved; missing or null timestamps use one UTC instant captured from the server clock for the whole import. Malformed timestamps and null entries return 400, and every entry is validated before any write.

Import requires ownership of the event and proposal but neither a configured feedback period nor an open collection window. The route determines the destination session; body IDs, routing references, and request metadata are not imported. `IFeedbackService.ImportSessionAsync` is called with null settings, so existing settings and feedback are not replaced. Every imported entry receives a new ID and empty request metadata; reimporting a file adds duplicates.

The Web file limit is 10 MB. The endpoint's body limit is `10 * 1024 * 1024 + 16384` bytes, including the envelope, checked even without `Content-Length`. The anonymous participant endpoints retain their separate 16384-byte limit and rate limiter. Writes are not transactional, so an interrupted import can leave some entries persisted; refresh and inspect feedback before retrying.

For runnable success and validation-error requests, see [Feedback.http](Feedback.http), which uses the launch profile's local port 7147. Set its base URL and owner/event/proposal variables to match your local host and data.

## Local configuration and run

Prerequisites: .NET 10 SDK, Azure Functions Core Tools v4, and Azurite with Blob, Queue, and Table endpoints enabled. The checked-in `local.settings.json` uses the standard local emulator values:

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "StorageTableName": "TalksOps",
    "StorageTokensConsumptionTableName": "TokensConsumption",
    "StorageFeedbackTableName": "SessionsFeedback",
    "StorageConnectionString": "UseDevelopmentStorage=true",
    "EventDataExtraction__RateLimit__PermitLimit": "1",
    "EventDataExtraction__RateLimit__WindowSeconds": "60"
  }
}
```

The rate-limit settings are optional and default to one extraction request per user per 60-second window when omitted. `EventDataExtraction__RateLimit__PermitLimit` sets the request count, and `EventDataExtraction__RateLimit__WindowSeconds` sets the window length; both must be positive integers. The limiter is held in memory per Function App instance, so scaling out increases the aggregate allowance.

Event extraction is registered only when all three Foundry settings are present: `FoundryEndpoint` (the HTTPS resource endpoint), `FoundryProjectName`, and `FoundryDeploymentName`. Add them to the local Functions settings to enable extraction locally. The process identity must also be signed in through `DefaultAzureCredential` and authorized to use the Foundry deployment. If these settings are absent, the extraction endpoint returns HTTP 503 with `Event extraction is not configured.` Keep these values environment-specific; do not commit deployment-specific endpoints or credentials.

Start Azurite in one terminal, then run the Functions host from this project directory:

```powershell
azurite
func start --port 7071
```

Azurite's standard Table endpoint is `http://127.0.0.1:10002/devstoreaccount1`. With a local connection string, the application creates `TalksOps`, `TokensConsumption`, and `SessionsFeedback` on startup. `StorageTokensConsumptionTableName` and `StorageFeedbackTableName` can override the dedicated table names; all three names must be distinct. `StorageFeedbackTableName` defaults to `SessionsFeedback` when omitted. Set the Web server's `Feedback:PublicBaseUrl` to the public Web origin locally when testing QR links; it is not needed by Functions. The Web project's development API base address defaults to `http://localhost:7071/`; use the same port or update `TalksOpsApi:BaseAddress`. If your local host uses Function keys, configure the matching key in Web user secrets as `TalksOpsApi:FunctionKey`; leave it empty if the local host accepts requests without a key.

Every successful Foundry call records the user ID, UTC completion timestamp, deployment, available input/output token counts, and source CFP URL in the separate table. The record is written before parsing the model response. Storage failures are logged but do not block the extraction response; failed Foundry calls are not recorded.

`StorageConnectionString` takes precedence over `StorageUri`. For Azure, leave the connection string unset and configure `StorageUri` with the Table service endpoint so `DefaultAzureCredential` is used. Do not put real account keys in source control. See the root [README](../../README.md) and [infrastructure guide](../../infra/README.md) for security boundaries and Azure configuration.
