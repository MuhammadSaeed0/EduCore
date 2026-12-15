# Builds a release of EduCore ready to upload: the Angular client, the published API and an
# idempotent SQL script of the schema. Uploads nothing and needs no credentials.
# Output: artifacts/publish (site files), artifacts/educore-schema.sql, artifacts/educore-<version>.zip
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'

Push-Location $root
try {
    if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
    New-Item -ItemType Directory -Force $artifacts | Out-Null

    Push-Location (Join-Path $root 'client')
    try {
        npm ci
        if ($LASTEXITCODE -ne 0) { throw 'npm ci failed' }
        npx ng build
        if ($LASTEXITCODE -ne 0) { throw 'ng build failed' }
    }
    finally { Pop-Location }

    dotnet publish src/EduCore.Api -c Release -r win-x86 --self-contained false -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

    # Development-only settings must not reach the server.
    Remove-Item -ErrorAction SilentlyContinue (Join-Path $publish 'appsettings.Development.json')

    dotnet tool restore
    dotnet ef migrations script --idempotent --project src/EduCore.Infrastructure --startup-project src/EduCore.Api `
        --output (Join-Path $artifacts 'educore-schema.sql')
    if ($LASTEXITCODE -ne 0) { throw 'migration script failed' }

    $version = (git rev-parse --short HEAD).Trim()
    $zip = Join-Path $artifacts "educore-$version.zip"
    if (Test-Path $zip) { Remove-Item -Force $zip }
    Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip
    Write-Host "Site files: $publish"
    Write-Host "Archive:    $zip"
    Write-Host "Schema:     $(Join-Path $artifacts 'educore-schema.sql')"
}
finally { Pop-Location }
