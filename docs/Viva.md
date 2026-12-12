# Presentation and viva

## Presentation outline

1. Title and problem — where a cafe loses traceability between payment, kitchen and stock.
2. Objectives and scope — a single cafe using role-based staff accounts.
3. Role matrix and use cases — cashier, kitchen, inventory, manager and administrator.
4. Architecture — MVC, sales service, Identity and SQL Server.
5. Database — orders and lines, tenders, stock ledger and cost snapshots.
6. Live workflow — create a category/product, receive stock, sell with split tender, print receipt.
7. Kitchen and table flow — move a ticket from Pending to Completed.
8. Reporting — show sales, inventory and net profit. Export PDF and Excel.
9. Verification — show rejected sale, stock audit, authorized refund and test output.
10. Limitations and conclusion — payment terminal boundary and deployment prerequisites.

## Viva questions

**Why use a transaction at checkout?** The order, payments, stock, loyalty and audit must commit together. An invalid tender rolls back the operation, which preserves the original stock balance.

**Can two cashiers sell the last unit?** The service reads and writes under Serializable isolation. A competing query may block or conflict. The transaction that loses must retry and will then see current stock.

**Why use decimal money?** Base-10 quantities avoid binary floating-point artifacts in accounting calculations. The pricing service rounds monetary components explicitly.

**Why preserve item prices in the order?** Today's price and purchase cost may differ from the amounts recorded yesterday. The receipt and financial report reference sale-time snapshots.

**What does the request ID protect?** If a committed checkout response is lost, retrying with the same request identifier and cashier returns the original order.

**What occurs when an order is refunded?** Reversal tenders are appended. Unprepared stock is returned, loyalty entries reverse, and an active table is released. A reversal after preparation preserves consumed food costs.

**Where are card credentials stored?** The application records the payment method, amount and external transaction reference. Card credentials belong to the external terminal.

**How is a cashier prevented from viewing another cashier's receipts?** The server verifies the authenticated user's role and compares the receipt owner against the user's Identity ID.

**What is the profit calculation?** Net sales excluding tax, less net cost of goods sold and recorded operating expenses. Discounts and refunds reduce sales, while only refunds that returned stock reverse inventory cost.

**How could deployment handle a branch network?** Add tenant/branch keys and stock location, route authorization and reporting by branch, and test isolation and concurrent operations under load.
