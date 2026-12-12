# CafeFlow on Windows

## Upgrade from the earlier CafeFlow

1. Stop the old CafeFlow with Ctrl+C in PowerShell or Shift+F5 in Visual Studio.
2. Extract this ZIP to a separate folder. Open the extracted CafeFlow folder containing CafeFlow.sln. If you uploaded product images, copy the previous CafeFlow.Web\wwwroot\uploads folder to the same place in the new project before deleting the old folder.
3. In File Explorer's address bar type powershell and press Enter.
4. On the same Windows user account, the new project uses your existing SQL Server connection and CafeFlow login. Keep SQL Server LocalDB and the CafeFlow database installed. If this is a fresh Windows account or PC, follow README.md to initialize SQL Server and create an administrator.

## Connect MongoDB

1. Finish installing MongoDB Community Server from its Windows MSI. Select **Install MongoD as a Service** and start the **MongoDB** service if it is stopped.
2. In PowerShell in the solution folder, run the following command. It checks port 27017 and stores the MongoDB settings.

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Setup-MongoDB.ps1
   ```

3. Start the application.

   ```powershell
   dotnet run --project .\CafeFlow.Web -- --urls "https://localhost:7242"
   ```

4. Open https://localhost:7242 and sign in as Super Admin. Click **Database connections** in the sidebar. You should see **Connected** for both databases.
5. Perform an audited action, such as saving a product. Allow about one minute for sync, then refresh the page to see the MongoDB activity count.

SQL Server stores accounts, products, orders, stock and financial reports. MongoDB stores a copy of activity records. The ZIP includes the integration and setup files. The database servers and your live data are managed on your PC.
