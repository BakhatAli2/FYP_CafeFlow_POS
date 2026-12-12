# CafeFlow ko GitHub aur Azure par deploy karna

## 1) GitHub par upload
```bash
cd CafeFlow
git init -b main            # agar pehle se nahi hua
git add .
git commit -m "Initial CafeFlow commit"
# github.com par naya EMPTY private repo "CafeFlow" banayen, phir:
git remote add origin https://github.com/<APNA-USERNAME>/CafeFlow.git
git push -u origin main
```

## 2) Azure resources (portal.azure.com)
1. **Resource group**: `cafeflow-rg`
2. **Azure SQL Database** (SQL Database -> Create). "Apply free offer" select karein agar mile. Server banate waqt admin login/password yaad rakhein.
   - Networking: *Allow Azure services* ON, aur *Add current client IP* ON.
3. **App Service** (Web App): Runtime **.NET 10 (LTS/STS)**, OS **Linux**, plan Free F1 ya B1.
   - Naam wahi rakhein jo `.github/workflows/azure-deploy.yml` mein `AZURE_WEBAPP_NAME` hai.
4. Web App -> **Settings -> Environment variables** mein ye add karein:
   | Name | Value |
   |---|---|
   | `ConnectionStrings__CafeFlow` | Azure SQL ki ADO.NET connection string (password bhar kar) |
   | `Bootstrap__Email` | admin email |
   | `Bootstrap__Password` | 12+ chars strong password |
   Connection string "Connection strings" section ke bajaye yahan `ConnectionStrings__CafeFlow` naam se hi dein.

## 3) Database tayyar karna (sirf ek baar, apne PC se)
PowerShell mein (apni values ke saath):
```powershell
$env:ConnectionStrings__CafeFlow = "Server=tcp:<server>.database.windows.net,1433;Database=<db>;User ID=<user>;Password=<pw>;Encrypt=True;"
$env:Bootstrap__Email = "admin@yourcafe.com"
$env:Bootstrap__Password = "<strong password>"
dotnet run --project .\CafeFlow.Web -- --init-db
```
Ye migrations lagata hai, roles banata hai aur pehla admin bana deta hai.

## 4) Auto-deploy jodna
1. Web App -> **Overview -> Download publish profile** (.PublishSettings file).
2. GitHub repo -> **Settings -> Secrets and variables -> Actions -> New repository secret**
   - Name: `AZURE_WEBAPP_PUBLISH_PROFILE`, Value: us file ka poora content.
3. Web App ke **Configuration -> General settings** mein *SCM Basic Auth Publishing* ON karein (publish profile ke liye zaroori).
4. Ab har `git push` par app khud deploy hogi (Actions tab mein dekhein).

## 5) Mobile par chalana
Browser mein `https://<webapp-naam>.azurewebsites.net` kholen. HTTPS hone ki wajah se Chrome menu -> **Add to Home screen / Install app** se CafeFlow app ki tarah install ho jata hai (project mein PWA manifest + service worker hai). QR table ordering bhi ab public URL par chalegi.

## Dhyan dein
- Product images `wwwroot/uploads` mein save hoti hain; har deploy par ye folder reset ho sakta hai. Lambay arse ke liye Azure Blob Storage use karein.
- MongoDB audit copy optional hai; Azure par chahiye to Atlas ka URL `MongoAudit__ConnectionString` mein dein.
- Free F1 plan "always on" nahi hota, pehli request slow ho sakti hai.
- `dotnet-version: 10.0.x` ke liye App Service par .NET 10 runtime available hona chahiye; na ho to region badal kar dekhein.
