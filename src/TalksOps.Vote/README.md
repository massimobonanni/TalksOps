# TalksOps.Vote

This .NET 10 Razor Pages application is the starting point for the separate anonymous feedback site. The voting page is not implemented yet; requests currently return 404. The existing public feedback page remains in `TalksOps.Web`.

Run the Functions API locally and start this project with:

```powershell
dotnet run --project src/TalksOps.Vote
```

The local HTTP profile listens on `http://localhost:5292`. The server-side named HTTP client `TalksOpsApi` uses `TalksOpsApi:BaseAddress` (default `http://localhost:7071/`); override it with the `TalksOpsApi__BaseAddress` environment variable when necessary. Use an absolute base URL ending in `/`. The project references `TalksOps.ApiClient` for its shared feedback contracts. It does not configure a Function key or user authentication.

The `vote` service is declared in `azure.yaml`, but its App Service and API endpoint configuration still need to be provisioned in the later infrastructure task. No Azure deployment is performed by adding the service.
