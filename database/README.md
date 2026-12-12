# SQL Server setup

Use either the application initialization command in the main README or install the schema through SSMS:

1. Connect to the target instance and execute `CreateDatabase.sql`.
2. Open `Schema.sql` and select **CafeFlow** in the SSMS database dropdown. Execute the script. The generated EF script includes an initial migration and guards it with the migration history table.
3. Set the application's connection and bootstrap configuration. Run `dotnet run --project CafeFlow.Web -- --init-db` from the solution root. It verifies migration state and provisions the Identity roles and first administrator.
4. Remove the bootstrap password after successful initialization.

To regenerate the SQL after an approved schema change:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.15
dotnet ef migrations script --idempotent --project CafeFlow.Infrastructure --startup-project CafeFlow.Web --output database/Schema.sql
```

## Backup and recovery

In SSMS use **Tasks → Back Up**, choose a full backup and store it off-server using the access controls for the cafe's business data. Back up the product image folder and persistent data protection keys separately. Confirm a restore in an isolated instance before relying on the backup. In a recovery, stop application writes, restore to a recovery database through **Restore Database**, verify receipt counts and movement balances, restore matching images and keys, then update the application connection and reopen service. The database files and backup target paths are specific to your SQL Server host.
