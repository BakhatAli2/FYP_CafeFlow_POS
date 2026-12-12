# Verification and scope

## Automated verification

The pricing suite covers two-decimal calculations, discount order, split payment balancing, required external references and refund-aware financial arithmetic. Run `dotnet test` from the solution root. The workflow test in `CafeFlow.Tests` is opt-in and uses an isolated temporary database. Follow the test instructions below.

## Operational acceptance checks

| Scenario | Expected |
|---|---|
| Sign in as cashier, request staff accounts or salary data | Access denied |
| Create and edit a category; delete one used by a product | Linked category remains |
| Create a product and record a purchase | Stock increases with a movement and updated valuation |
| Checkout with insufficient stock or mismatched tender | Cart rejected, stock and orders unchanged |
| Checkout with two valid tenders | One order, two tenders, one movement per line, kitchen ticket visible |
| Retry with same request ID | Same receipt and no additional stock deduction |
| Transition Pending, Preparing, Ready, Completed | Status changes in order, table returns to available |
| Refund a pending order | Reversal tender, stock returned and loyalty reversal recorded |
| Refund a prepared order | Reversal tender with no stock returned |
| Filter and export a report | Same groups in filtered view and both exports |

## Scope and integrations

Implemented workflows are staff sign-in and role assignment, catalog, register, payment recording, full reversals, kitchen status, tables and reservations, customer loyalty, employee directory and attendance, stock and supplier ledgers, expenses, business analytics and financial reports. Supplier invoices are single product lines, and salary is a profile value with payroll expense recording. Low-stock alerts appear on the stock/report views and dashboard. Employee activity is recorded in the actor-indexed audit ledger.

External payment settlement, card capture, silent printer control, partial refunds, coupon campaigns, multi-site tenancy, a dedicated notification inbox, advanced forecasts and payroll history are outside this version. Barcode support assumes keyboard input. Cafe branding uses the configured name. The registered reservation start time is entered in UTC. PDF export uses a standard PDF font with ASCII fallback for non-Latin group labels. Use Excel to retain international text.

## Verification results

- .NET SDK 10.0.404 compiled all five projects and Razor views with zero build errors or warnings.
- Eight automated cases passed, including the isolated SQL Server Developer 2025 workflow for invalid tender, insufficient stock, repeated checkout and pending cancellation.
- SQL-backed HTTP acceptance checks passed for administrator provisioning, staff sign-in, cashier restrictions, category edits and referenced delete protection, product create/edit, purchase/payment entries, split-tender checkout, receipt retrieval, kitchen transitions, prepared refunds, all report types and both export formats.
- EF Core reported no model changes pending. The archive contains the actual migration and the idempotent SQL generated from it.
- JavaScript syntax was checked with Node. The redesigned project passed the Chromium acceptance workflow against SQL Server. Screenshots are in this folder under screenshots.

To repeat the SQL integration test, point `CAFEFLOW_SQL_TEST` to a non-production SQL Server instance using an account permitted to create and delete databases. The test overrides the initial database name with a unique `CafeFlowTest_…` value.

```powershell
$env:CAFEFLOW_SQL_TEST = 'Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True'
dotnet test
Remove-Item Env:CAFEFLOW_SQL_TEST
```

The redesigned build passed eight automated tests, browser checkout and reporting checks, and a MongoDB 7 integration check that confirmed activity records from SQL Server, including a checkout event, were copied into the configured MongoDB collection.

The updated edition passed the eight automated tests and browser workflow. Browser checks also confirmed both database connection indicators and denied the database page to a cashier. A live MongoDB check confirmed audited writes replicated from SQL Server.
