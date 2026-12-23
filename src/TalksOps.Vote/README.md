# TalksOps.Vote

This .NET 10 Razor Pages application serves anonymous feedback at `/{sessionId}`. The server calls the Functions API to check availability and submit ratings; only a `201 Created` response confirms submission. The API remains authoritative for the voting window. Responses are not cached, and API errors and rate limiting are displayed without automatic retries. Other routes, including the root, return 404. The existing public feedback page remains in `TalksOps.Web` until its separate retirement task.

Run the Functions API locally and start this project with:

```powershell
dotnet run --project src/TalksOps.Vote
```

The local HTTP profile listens on `http://localhost:5292`. The server-side named HTTP client `TalksOpsApi` uses `TalksOpsApi:BaseAddress` (default `http://localhost:7071/`); override it with the `TalksOpsApi__BaseAddress` environment variable when necessary. Use an absolute base URL ending in `/`. The project references `TalksOps.ApiClient` for its shared feedback contracts. It does not configure a Function key or user authentication.

The `vote` service is declared in `azure.yaml`. Bicep provisions its Linux App Service on the speaker app's shared plan and configures the Functions endpoint. Its default HTTPS hostname supplies the speaker app's public feedback base URL and the `FEEDBACK_PUBLIC_BASE_URL` output. Provisioning configuration alone does not deploy the application.
