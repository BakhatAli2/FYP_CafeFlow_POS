# User and administrator manual

## Staff access

| Role | Workspace and allowed actions |
|---|---|
| Super Admin | Full access, role assignment and business settings |
| Manager | Dashboard, catalog, refunds, kitchen, inventory, customers, employees, attendance, audit and financial reports |
| Cashier | Register, own receipts and sales history, customer profiles, tables and bookings |
| Kitchen Staff | Kitchen board and preparation transitions |
| Inventory Manager | Suppliers, purchases, supplier payments, stock ledger and stock/supplier reports |

### Register and receipt

Click a product or focus the search box and scan a keyboard-wedge barcode followed by Enter. Adjust the cart quantities. Select Dine-in, Takeaway, or Delivery. A dine-in table can be assigned when available. Choose a customer to redeem points or leave Walk-in selected. Use notes and priority for kitchen instructions. Confirm the amount on the payment dialog, then record cash or enter the transaction reference for a card, wallet, or transfer already confirmed by the separate terminal. For split payments, list each tender and use **Fill remaining amount** on the last row. Open the receipt and print from the browser. Choose an 80 mm paper profile when using a supported thermal printer.

Once a payment is submitted, retain the open checkout if the result is uncertain. Retry the same checkout using the same collected payment or check order history before collecting again. The server reuses an existing order when the same request ID is submitted by its original cashier.

### Kitchen and tables

Open Kitchen display for orders refreshed every eight seconds. Start preparation, mark ready, then complete after handoff. Table occupancy is assigned at checked-out dine-in and released by completion or reversal. Users can mark a table reserved manually. Bookings are entered in UTC, support a two-hour overlap check, and block unassigned bookings from being used by a nearby checkout. Edit reservation status manually to reflect the booking lifecycle. Delivery notes may contain dispatch instructions. Remove personal data from notes once business retention requirements permit it.

### Inventory and suppliers

Create categories and products first. Products start with zero stock. Record purchases against suppliers and products. Purchases add to stock and update weighted-average cost. Record supplier payments against their purchase and view the amount due in the Supplier report. For stock-in, stock-out, shrinkage or stock corrections, enter a signed quantity and reason in the stock ledger. Archive products to preserve historical orders. Use the inventory reports for current valuation and items below their configured threshold.

### Customers, staff and expenses

Add a customer record, store contact information if supplied, and use the profile for feedback, purchase history and points. Staff accounts and employee records are separate, with optional linking. Add attendance by employee and work date. Record expenses against an expense category and choose a payment method. Salary is a restricted profile field. Payroll disbursements can be recorded as expenses.

### Reports and financial rules

Select the report type and inclusive dates. Use group search, sorting, paging, PDF/Excel export or browser print. Inventory and low stock are current snapshots. Sales groupings use the cafe offset. Receipt totals include tax. Product/category reports use extended item prices minus reversed quantities without apportioning order discounts, service charges, or tax. P&L uses net product proceeds plus service charges excluding tax. Refunds enter the period in which they occurred. Receipt cost is frozen at checkout. Reverse that cost only for stock returned from a Pending order. Prepared items sent to waste retain their cost. Subtract recorded expenses to calculate net profit. Purchase payments represent settlement of stock purchases and should not also be recorded as operating expenses solely because cash changed hands.

### Administration and deployment

- Configure name, currency, sales/service rates, discount limit, point earning/redemption, and time-zone offset in Business settings. Currency locks after the first sale.
- Use an administrator to register accounts and update roles. Finance and employee records are restricted by server authorization. Use separate accounts for each operator.
- Run migrations and the seed command under a maintenance account. For the running application, use a separate database principal limited to its required data operations.
- Retain ASP.NET Data Protection keys on persistent, access-controlled storage. Restrict write access to the product upload directory and include images in backups.
- Terminate HTTPS using a trusted certificate, configure proxy forwarding for the actual infrastructure, and collect errors and login events centrally. Keep development secrets out of deployment.
- Back up SQL Server and uploaded images. See the database folder for SSMS commands and restoration guidance.
