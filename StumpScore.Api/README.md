# StumpScore API

ASP.NET Core 8 Web API built with C#.

## Local development

```bash
dotnet restore
dotnet run
```

The application serves the StumpScore web client from `wwwroot`, exposes REST endpoints under `/api`, and publishes match score updates through SignalR at `/hubs/matches`.

Configure `SPORTMONKS_API_TOKEN` as an environment variable to enable provider-backed professional cricket data. Never commit secrets.
