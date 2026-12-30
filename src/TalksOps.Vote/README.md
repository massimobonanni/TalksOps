# TalksOps.Vote

This .NET 10 Razor Pages application serves anonymous feedback at `/{sessionId}` on its own Azure App Service hostname. It has no login or speaker routes; other routes, including the root, return 404. The server calls the existing Functions API to check availability and submit ratings; the API remains authoritative for the voting window, and only a `201 Created` response confirms submission. Responses are not cached, and API errors and rate limiting are displayed without automatic retries.

Public reads and submissions use the Function's existing shared in-memory limit of exactly 60 requests per minute for each observed IP address and Function App instance. The same quota covers GET and POST; throttled requests return `429` and `Retry-After` when available. It is not a Vote-site or per-session quota, and scale-out can increase the aggregate allowance.

Run the Functions API locally and start this project with:

```powershell
dotnet run --project src/TalksOps.Vote
```

The local HTTP profile listens on `http://localhost:5292`. The server-side named HTTP client `TalksOpsApi` uses `TalksOpsApi:BaseAddress` (default `http://localhost:7071/`); override it with the `TalksOpsApi__BaseAddress` environment variable when necessary. Use an absolute base URL ending in `/`. The project references `TalksOps.ApiClient` for its shared feedback contracts. It does not configure a Function key or user authentication.

The `vote` service is declared in `azure.yaml`. Bicep provisions its Linux App Service on the speaker app's shared plan and configures the Functions endpoint. Its default HTTPS hostname supplies the speaker app's public feedback base URL and the `FEEDBACK_PUBLIC_BASE_URL` output. Provisioning configuration alone does not deploy the application. For an ordered provision → Vote deploy and smoke test → Web deploy, including the concurrent limiter check, see the [infrastructure guide](../../infra/README.md#ordered-vote-smoke-test-and-web-cutover).

## Package version

Vote and its referenced solution libraries receive the same environment-specific `<major>.YYMM.DD.<revision>` assembly and file versions as the other services packaged in one `azd package --all -e <environment>` invocation (with numeric day components normalized). The UTC daily counter is managed by AZD; the major defaults to `1`. Deploy the resulting Vote ZIP with `azd deploy vote -e <environment> --from-package <vote-zip-path>` to preserve its embedded version.

Packaging uses PowerShell 7 on Windows and `sh` on Linux/macOS and must be serialized per environment; it creates no commits. The visible version label is in the speaker Web app's footer, not the public Vote site. See [package versioning](../../README.md#package-versions) for configuration, limits, and local-build behavior.
