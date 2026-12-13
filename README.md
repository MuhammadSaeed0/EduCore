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

Each centre is identified by the request host name (`CentreDomains` table). In Development an empty
database is seeded with fictional centres, so open one of:

| URL | Result |
| --- | --- |
| <http://alnoor.localhost:5080> | Alnoor centre (primary domain) |
| <http://alnoor-eg.localhost:5080> | Same Alnoor centre (secondary domain) |
| <http://mostakbal.localhost:5080> | Mostakbal centre |
| <http://suspended.localhost:5080> | Suspended centre: API returns 403 |
| <http://localhost:5080> | Unregistered host: 404 |

`GET /api/health` works on any host and returns no tenant data.

For frontend development with live reload, run the API as above and `npx ng serve` in `client/`
(requests to `/api` are proxied to port 5080).

## Configuration

The connection string is `ConnectionStrings:EduCore`. Development uses the LocalDB value in
`appsettings.Development.json`. Other environments must set the environment variable
`ConnectionStrings__EduCore`; never commit credentials.

## Tests

```bash
dotnet test                          # API + database tests
cd client && npx ng test --watch=false
```

The .NET integration tests create a temporary database `EduCore_Test_<guid>` on `(localdb)\EduCore`,
apply the migrations, and drop it afterwards. To use another server, set `EDUCORE_TEST_SQLSERVER`
to a connection string without a database name.
