# CafeFlow
Smart Cafe Point of Sale & Management System · Final Year Project

CafeFlow is a single-cafe staff application built with ASP.NET Core MVC, Identity, EF Core, and SQL Server. Use the register to create a paid order, the kitchen display to prepare it, and inventory and reporting to reconcile stock and revenue.

Start with [START-HERE.md](START-HERE.md) for the Windows upgrade and MongoDB setup.

## Run on Windows

1. Install the .NET 10 SDK, Visual Studio 2026 with the **ASP.NET and web development** workload, SQL Server Developer or Express, and SQL Server Management Studio. Open `CafeFlow.sln`.
2. Start SQL Server. In a PowerShell terminal at the solution root, set the development environment and supply your connection string and first administrator. LocalDB example:

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "Development"
   dotnet user-secrets set "ConnectionStrings:CafeFlow" 'Server=(localdb)\MSSQLLocalDB;Database=CafeFlow;Integrated Security=True;TrustServerCertificate=True' --project CafeFlow.Web
   dotnet user-secrets set "Bootstrap:Email" "admin@yourcafe.example" --project CafeFlow.Web
   dotnet user-secrets set "Bootstrap:Password" "<your unique strong password>" --project CafeFlow.Web
   dotnet dev-certs https --trust
   dotnet restore
   dotnet build
   dotnet run --project CafeFlow.Web -- --init-db
   dotnet user-secrets remove "Bootstrap:Password" --project CafeFlow.Web
   dotnet test
   dotnet run --project CafeFlow.Web
   ```

   Replace the password placeholder with at least 12 characters including uppercase, lowercase, a digit, and a symbol. For SQL Server Express, replace the server value with `.\SQLEXPRESS`. For another instance, use the same server shown in SSMS. On a deployment, use encrypted SQL connections with a trusted server certificate.
3. Open **https://localhost:7142**. In Visual Studio, set **CafeFlow.Web** as the startup project and run the **CafeFlow HTTPS** profile.

The initialization command applies committed EF migrations, seeds lookup rows, provisions five Identity roles and creates the first administrator using Identity password hashing. No sample sales, staff passwords, or business records are included. To use environment variables set `ConnectionStrings__CafeFlow`, `Bootstrap__Email` and `Bootstrap__Password` in the app environment. SQL Server on Linux or Docker may be used with the same commands and an appropriate connection string.

## Start the cafe workflow

1. Add a product under **Products**, then add stock in **Stock movement ledger** or **Stock purchases**.
2. Create staff accounts and assign roles. Optionally link an account to an employee profile.
3. Open **Register**, choose service type and products, then record payment. Open and print the receipt.
4. On **Kitchen display**, move the ticket through Pending/SentToKitchen, Preparing, Ready and Completed.
5. For **QR Table Ordering**, add tables under **Management → Cafe tables**, print QR codes from **Table QR codes** (`/Waiter/QrCodes`), scan `/order/{token}` on mobile, confirm in **Waiter portal** (`/Waiter/Index`), prepare in **Kitchen display**, serve in **Waiter portal**, and settle the bill in **Register**.
6. Review **Dashboard**, **Reports**, and the stock ledger. Use **Business settings** to configure rates before operation.

## Mobile PWA & Android APK

CafeFlow includes PWA support (`manifest.webmanifest` + `sw.js`) and a `.NET MAUI` Android APK wrapper (`mobile/CafeFlow.Mobile`). Read [Mobile, QR Ordering, Waiter & APK Guide](docs/Mobile-And-QR-Guide.md) for LAN hosting, role test accounts, and building the Android `.apk` with `.\Build-AndroidApk.ps1`.

## Project contents

| Path | Purpose |
|---|---|
| `CafeFlow.Domain` | Entities, roles and state enums |
| `CafeFlow.Application` | Checkout contract, totals, and financial calculations |
| `CafeFlow.Infrastructure` | EF model, migrations, and transactional sales service |
| `CafeFlow.Web` | MVC, Identity, API, views, JavaScript and local frontend dependencies |
| `CafeFlow.Tests` | Calculation and integration tests |
| `database` | SSMS setup and operational SQL guidance |
| `docs` | FYP report, diagrams, manuals, testing record and viva preparation |

Read [User and administrator manual](docs/Manual.md), [FYP report](docs/FYP-Report.md), [Verification and scope](docs/Verification.md) and [Viva and presentation](docs/Viva.md).

## Upgrade an existing Windows installation

Stop CafeFlow with **Ctrl+C**, extract the redesigned archive into a separate folder, and open PowerShell in its extracted `CafeFlow` folder. The project uses the same user-secrets ID and SQL Server schema. Run `dotnet build` and then `dotnet run --project .\CafeFlow.Web`. Sign in with your existing CafeFlow account. If you uploaded product images, copy the old `CafeFlow.Web\wwwroot\uploads` folder into the same location in this copy. For a fresh setup, follow the installation steps above.

## Optional MongoDB audit history

SQL Server serves login, checkout, stock, reporting, and other operations. MongoDB can additionally store a copy of the activity log, including its existing entries. To enable the copy, start MongoDB locally or obtain a connection string from a MongoDB Atlas deployment. In your local PowerShell terminal:

```powershell
dotnet user-secrets set 'MongoAudit:ConnectionString' 'mongodb://127.0.0.1:27017' --project .\CafeFlow.Web
dotnet user-secrets set 'MongoAudit:Database' 'cafeflow_audit' --project .\CafeFlow.Web
dotnet run --project .\CafeFlow.Web
```

For Atlas, enter your own connection string in the first command. Open `cafeflow_audit.activity` in MongoDB Compass after performing an audited action, such as adding a product. Sync runs at startup and then approximately once a minute. Give each source SQL database its own MongoDB database to avoid audit ID collisions. Use a MongoDB account restricted to that destination. Remove the connection user secret and restart to disable the copy. An unreachable MongoDB server is logged and retried while SQL Server operations continue.
