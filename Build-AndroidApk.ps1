param(
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$proj = Join-Path $PSScriptRoot "mobile\CafeFlow.Mobile\CafeFlow.Mobile.csproj"
Write-Host "Restoring and building CafeFlow Android APK ($Configuration)..."
dotnet restore $proj --force
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet publish $proj -f net10.0-android -c $Configuration -p:AndroidPackageFormat=apk
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$outDir = Join-Path $PSScriptRoot "mobile\CafeFlow.Mobile\bin\$Configuration\net10.0-android\publish"
Write-Host "`nAPK output directory: $outDir"
Get-ChildItem -Path $outDir -Filter "*.apk" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host " -> $($_.FullName)" }
