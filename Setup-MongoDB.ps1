param(
    [string]$Database = 'cafeflow_audit'
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'CafeFlow.Web\CafeFlow.Web.csproj'
if (-not (Test-Path $project)) {
    throw 'Extract the complete project before running this script.'
}
if (-not (Test-NetConnection -ComputerName 127.0.0.1 -Port 27017 -InformationLevel Quiet -WarningAction SilentlyContinue)) {
    throw 'MongoDB is not listening on port 27017. Install MongoDB Community Server and start the MongoDB service in Windows Services.'
}
dotnet user-secrets set 'MongoAudit:ConnectionString' 'mongodb://127.0.0.1:27017' --project $project
if ($LASTEXITCODE -ne 0) { throw 'Could not save the MongoDB connection setting.' }
dotnet user-secrets set 'MongoAudit:Database' $Database --project $project
if ($LASTEXITCODE -ne 0) { throw 'Could not save the MongoDB database name.' }
Write-Host 'MongoDB settings saved. Restart CafeFlow and open Database connections as Super Admin.'
