# TalksOps.Vote

This .NET 10 Razor Pages application serves anonymous feedback at `/{sessionId}`. The server calls the Functions API to check availability and submit ratings; only a `201 Created` response confirms submission. The API remains authoritative for the voting window. Responses are not cached, and API errors and rate limiting are displayed without automatic retries. Other routes, including the root, return 404. The existing public feedback page remains in `TalksOps.Web` until its separate retirement task.

Run the Functions API locally and start this project with:

```powershell
dotnet run --project src/TalksOps.Vote
```

The local HTTP profile listens on `http://localhost:5292`. The server-side named HTTP client `TalksOpsApi` uses `TalksOpsApi:BaseAddress` (default `http://localhost:7071/`); override it with the `TalksOpsApi__BaseAddress` environment variable when necessary. Use an absolute base URL ending in `/`. The project references `TalksOps.ApiClient` for its shared feedback contracts. It does not configure a Function key or user authentication.

The `vote` service is declared in `azure.yaml`, but its App Service and API endpoint configuration still need to be provisioned in the later infrastructure task. No Azure deployment is performed by adding the service.
