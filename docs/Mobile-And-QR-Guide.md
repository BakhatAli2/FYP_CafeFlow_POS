# CafeFlow Mobile, QR Ordering, Waiter Portal & Android APK Guide

## 1. Role-Based Portals & Account Creation

CafeFlow uses ASP.NET Core Identity with salted PBKDF2 password hashing (`PasswordHasher<IdentityUser>`) and cookie authentication.

| Role | Default Landing Portal | Capabilities |
|---|---|---|
| **Super Admin** | `/Home/Index` (Dashboard) | Full access: Staff Accounts, Database, Settings, Reports, Waiter, Kitchen, POS, Management |
| **Manager** | `/Home/Index` (Dashboard) | Operations dashboard, Reports, Menu/Tables/Staff management, Waiter, Kitchen, POS |
| **Waiter** | `/Waiter/Index` (Waiter Portal) | Confirm/decline QR table orders, dispatch to kitchen, serve ready orders, view table status & QR codes |
| **Kitchen Staff** | `/Kitchen/Index` (Kitchen Display) | Live kitchen queue (`Pending`/`SentToKitchen` → `Preparing` → `Ready`), per-item & full-order prep |
| **Cashier** | `/Pos/Index` (POS Register) | Direct checkout, load & settle active unpaid table bills, split payments, receipts |
| **Inventory Manager** | `/manage/stock` | Purchases, stock movement ledger, suppliers, inventory reports |

### Creating Role Test Accounts
1. Initialize the database and first **Super Admin** account (see [README.md](../README.md)):
   ```powershell
   dotnet run --project .\CafeFlow.Web -- --init-db
   ```
2. Sign in as **Super Admin** and open **Staff accounts** (`/Account/Users`).
3. Create test accounts for each role (passwords must be at least 12 characters with uppercase, lowercase, a digit, and a symbol):
   - `waiter@cafeflow.local` → Role: `Waiter`
   - `chef@cafeflow.local` → Role: `Kitchen Staff`
   - `cashier@cafeflow.local` → Role: `Cashier`
4. Any logged-in user can change their own password via the key icon in the top bar (`/Account/ChangePassword`). Admins can also reset passwords or lock/unlock accounts in **Staff accounts**.

---

## 2. QR Table Ordering → Waiter → Chef → POS Flow

1. **Create Tables & Generate QR Codes**:
   - Open **Management → Cafe tables** (`/manage/tables`) and add tables (e.g. `Table 1`, `Table 2`).
   - Open **Table QR codes** (`/Waiter/QrCodes`) to view, test (`/order/{token}`), regenerate, or print QR cards.
2. **Customer Scans Table QR (`/order/{token}`)**:
   - Opens a mobile-friendly menu bound to that specific table (no login required).
   - Customer selects items, enters optional name/notes, and taps **Send order to waiter**.
   - Order is saved with status `PendingWaiter` (`IsPaid = false`), and the table becomes `Occupied`.
3. **Waiter Confirms & Dispatches (`/Waiter/Index`)**:
   - Waiter Portal refreshes automatically every 5 seconds.
   - Waiter reviews incoming QR orders, optionally edits kitchen notes or marks **Priority**, and clicks **Confirm & send to kitchen** (`PendingWaiter` → `SentToKitchen`, inventory deducted).
4. **Chef Prepares & Marks Ready (`/Kitchen/Index`)**:
   - Kitchen Display refreshes automatically every 5 seconds and shows confirmed `SentToKitchen` and direct POS `Pending` tickets.
   - Chef advances individual items or the entire ticket: `SentToKitchen` → `Preparing` → `Ready`.
5. **Waiter Serves Ready Items (`/Waiter/Index`)**:
   - Waiter sees `Ready` orders and clicks **Mark served** (`Ready` → `Served`).
6. **POS Checkout & Billing (`/Pos/Index`)**:
   - Cashier sees **Active table bills** at the top of the Register (or opens `/Pos/Index?tableId=...` from the Waiter Portal).
   - Clicking a table loads all unpaid orders for that table without duplicating orders or double-deducting stock.
   - Cashier can attach a loyalty customer, apply a discount, add extra POS items, and record single or split payments (`POST /api/orders/settle-table`).
   - Settling marks the order(s) paid & `Completed`, releases the table back to `Available`, and opens the printable receipt.

---

## 3. Running on Mobile & Building the Android APK

### Option A: Installable PWA (Any Mobile Browser)
- Run CafeFlow on your local network so phones can reach it:
  ```powershell
  $env:ASPNETCORE_ENVIRONMENT = "Development"
  $env:AllowHttp = "true"
  dotnet run --project .\CafeFlow.Web --urls "http://0.0.0.0:5142"
  ```
- Ensure Windows Firewall allows inbound TCP port `5142` on your private Wi-Fi network.
- On your Android phone (same Wi-Fi), open `http://<YOUR-PC-IP>:5142` in Chrome and tap **Add to Home screen / Install app** (powered by `manifest.webmanifest` and `sw.js`).

### Option B: Build & Install the Android APK (`CafeFlow.Mobile`)
`mobile/CafeFlow.Mobile` is a `.NET MAUI` Android wrapper project targeting `net10.0-android`.

#### Prerequisites
- .NET 10 SDK with `maui-android` workload (`dotnet workload install maui-android`)
- Android SDK (`ANDROID_HOME` configured) and JDK 17

#### Build the APK
From the solution root:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-AndroidApk.ps1
```
The compiled `.apk` files (including `com.cafeflow.pos-Signed.apk` for sideloading) are generated in:
`mobile\CafeFlow.Mobile\bin\Release\net10.0-android\publish\`

#### Install on Android Phone
1. Copy `com.cafeflow.pos-Signed.apk` to your Android phone (or run `adb install <path-to-apk>` with USB debugging enabled).
2. Open **CafeFlow** on your phone, tap **Server URL**, enter your CafeFlow server URL (e.g., `http://192.168.1.50:5142` for local Wi-Fi or `https://your-domain.com`), and tap **Save and Connect**.
   - If testing against local HTTPS (`dotnet dev-certs`), enable **Trust local dev HTTPS certificate** inside Server URL settings.
