# EduCore

Multi-tenant management platform for educational centres (ASP.NET Core 10, EF Core, SQL Server, Angular 22).

## Structure

```text
src/EduCore.Domain/          entities (no dependencies)
src/EduCore.Infrastructure/  EF Core DbContext, configurations, migrations
src/EduCore.Api/             Web API; also serves the Angular build from wwwroot
client/                      Angular app (built into src/EduCore.Api/wwwroot)
```

## Prerequisites

- .NET SDK 10.0.403 (pinned in `global.json`)
- Node.js 24 (see `.nvmrc`)
- SQL Server LocalDB

## First-time setup

```bash
sqllocaldb create EduCore -s     # dedicated LocalDB instance for this project
dotnet tool restore              # installs dotnet-ef from dotnet-tools.json
dotnet ef database update --project src/EduCore.Infrastructure --startup-project src/EduCore.Api
cd client && npm ci
```

## Run

```bash
cd client && npx ng build        # builds into src/EduCore.Api/wwwroot
dotnet run --project src/EduCore.Api --launch-profile http
```

Open <http://localhost:5080>. Health check: `GET /api/health`.

For frontend development with live reload, run the API as above and `npx ng serve` in `client/`
(requests to `/api` are proxied to port 5080).

## Configuration

The connection string is `ConnectionStrings:EduCore`. Development uses the LocalDB value in
`appsettings.Development.json`. Other environments must set the environment variable
`ConnectionStrings__EduCore`; never commit credentials.

## Tests

```bash
cd client && npx ng test --watch=false
```
