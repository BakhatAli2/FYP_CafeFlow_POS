# CafeFlow
## Smart Cafe Point of Sale & Management System

### Abstract

CafeFlow centralizes cafe checkout, kitchen preparation, stock recording, reservations and business reporting. It records orders, tenders, inventory movements and audit entries in a common SQL Server database. The system separates staff roles and consolidates recorded activity into daily, weekly and monthly analytics. The implementation uses ASP.NET Core MVC, Entity Framework Core, ASP.NET Core Identity and a responsive browser interface. Technical evaluation combines calculation tests, database migration checks and workflow validation described in the verification record.

### Introduction and problem statement

A typical small cafe may reconcile sales slips, handwritten kitchen tickets, a stock spreadsheet and supplier invoices at the end of a shift. Because each record is updated separately, a completed sale can fail to reach the kitchen or reduce the recorded stock. Refunds, discounts and taxes add ambiguity to profit calculations. CafeFlow models the sale, stock movement and tender as related records in a shared transaction.

### Objectives and scope

Capture paid orders and split tenders, keep preparation visible, attribute inventory changes to staff, and produce consistent operational and financial reports. Support one cafe database and a single base currency, with cashier, kitchen, inventory, manager and administrator roles. Include customer, loyalty, reservation, supplier, attendance and expenses records. External terminal authorization, bank settlement, and multiple cafe branches are outside the implemented scope.

### Literature and existing systems

Relational database design separates independently maintained facts into related tables. A normalized order header and line-item model records multiple products without repeating customer and cashier data, and historical price snapshots preserve accounting meaning after catalog edits. Transaction isolation protects integrity when cashiers compete for the same stock. Role-based access controls describe operational permissions through responsibilities such as cashier and manager. Existing POS products typically combine order handling, multiple tenders, inventory and food-preparation workflows. CafeFlow uses these patterns for a single-cafe academic implementation. The reference list identifies the database, MVC and access-control documentation underlying the design.

### Proposed system and software requirements

| ID | Requirement | Implementation |
|---|---|---|
| F01 | Authenticate staff and enforce separate duties | ASP.NET Core Identity and role checks |
| F02 | Maintain catalog and trace price changes | Product/category forms, archives and price ledger |
| F03 | Price carts and record split tender | Checkout service and register preview |
| F04 | Prevent overselling and partial writes | Serializable SQL transaction and stock checks |
| F05 | Communicate preparation progress | Polling kitchen board and guarded transitions |
| F06 | Maintain customers, reservations and staff | Role-protected management screens |
| F07 | Track stock, suppliers and supplier balances | Stock and purchase ledgers, supplier report |
| F08 | Calculate business performance | Orders, reversals and expenses with PDF/Excel exports |
| F09 | Provide payment and movement traceability | Reversal entries, signed stock entries and audit entries |

**Non-functional requirements.** Server authorization applies to every staff action. Concurrency preserves consistency and transient deadlocks are reported as retryable work. Business timestamps persist as UTC or as a local accounting date for expenses. The UI supports modern desktop and mobile browsers. Durable storage uses SQL Server and a persistent product image directory. End-to-end performance and scalability benchmarks are outside this evaluation.

### System architecture

```mermaid
flowchart LR
    Browser["Staff browser"] --> Web["ASP.NET Core MVC and API"]
    Web --> Service["Application contract and pricing"]
    Service --> Data["EF Core and Identity"]
    Data --> SQL["SQL Server"]
    Web --> Images["Product image storage"]
```

### Use cases

```mermaid
flowchart TD
    Cashier --> Checkout["Create paid order"]
    Checkout --> Receipt["Open receipt"]
    Kitchen --> Prepare["Advance preparation"]
    Inventory["Inventory manager"] --> Stock["Record purchase or adjustment"]
    Manager --> Finance["Review reports and reverse orders"]
    Admin["Super admin"] --> Staff["Assign staff roles"]
```

### ER diagram and database design

```mermaid
erDiagram
    CATEGORY ||--o{ PRODUCT : classifies
    PRODUCT ||--o{ ORDER_ITEM : sold_as
    CUSTOMER o|--o{ CAFE_ORDER : places
    CAFE_TABLE o|--o{ CAFE_ORDER : serves
    CAFE_ORDER ||--|{ ORDER_ITEM : contains
    CAFE_ORDER ||--|{ PAYMENT : records
    PRODUCT ||--o{ STOCK_MOVEMENT : changes
    CAFE_ORDER o|--o{ STOCK_MOVEMENT : triggers
    SUPPLIER ||--o{ PURCHASE : supplies
    PRODUCT ||--o{ PURCHASE : received_as
    PURCHASE ||--o{ SUPPLIER_PAYMENT : settled_by
    EMPLOYEE ||--o{ ATTENDANCE : attends
    CUSTOMER ||--o{ RESERVATION : makes
    CAFE_TABLE ||--o{ RESERVATION : booked_for
    EXPENSE_CATEGORY ||--o{ EXPENSE : classifies
    CUSTOMER ||--o{ LOYALTY_MOVEMENT : accumulates
    CAFE_ORDER ||--o{ LOYALTY_MOVEMENT : posts
```

The migration specifies the full schema, indexes and foreign keys. Product SKU, barcode, named lookup categories and request IDs are unique. Products carry current stock and cost, and stock movements record the signed quantity and resulting balance. Individual purchase records represent one supplier/product line. Order items snapshot product and category text, unit price and cost. Ledger tables preserve change history. SQL decimal monetary columns use precision 19 and scale 2.

### Class diagram

```mermaid
classDiagram
    class ISales {
        +Checkout()
        +Reverse()
        +Advance()
    }
    class SalesService
    class Store
    class Order
    class OrderItem
    class Payment
    ISales <|.. SalesService
    SalesService --> Store
    Store --> Order
    Order *-- OrderItem
    Order *-- Payment
```

### Order sequence and stock activity

```mermaid
sequenceDiagram
    participant R as Register
    participant A as Checkout API
    participant S as Sales service
    participant D as SQL Server
    R->>A: Submit cart, request ID and tenders
    A->>S: Validate and execute checkout
    S->>D: Begin serializable transaction
    S->>D: Read stock, settings and prior request
    alt Cart and tenders valid
        S->>D: Insert order, tenders, movements and audit
        S->>D: Commit
        A-->>R: Receipt URL
    else Rejected
        S->>D: Roll back
        A-->>R: Correctable error
    end
```

```mermaid
flowchart TD
    Start["Record stock operation"] --> Read["Read balance"]
    Read --> Verify{"Result nonnegative?"}
    Verify -->|Yes| Log["Update product and append movement"]
    Log --> Commit["Commit transaction"]
    Verify -->|No| Reject["Reject change"]
```

### Implementation and testing

ASP.NET handles cookie sign-in, antiforgery validation, model rendering and request routing. Calculations use decimal amounts and round service and tax at two decimals. SQL is generated by EF Core from typed queries. Cashiers submit product IDs and quantities to the API. The application reloads prices and validates tender; successful writes are part of one database transaction. The kitchen interface polls the server for tickets. See the verification file for test results and outstanding visual checks. The project should be evaluated in a separate cafe test database before operational use.

### Limitations and future enhancements

External payment capture and refunds require a separate terminal. Restaurant-grade hardware integration should implement a processor SDK, callbacks and settlement reconciliation. Receipt printing uses a browser and printer driver. Reservations use fixed two-hour windows and manual status updates. Forecasting is a trailing-average estimate. Additional work could include coupon codes, partial refunds, multi-branch operations, payroll history, graphical inventory alert center and production load testing.

### Conclusion

CafeFlow links register, kitchen, stock and reporting workflows through transaction records and staff authorization. The system retains financial and inventory history when products or prices change, and records the staff actor for consequential operations.

### References

- Microsoft, [ASP.NET Core MVC overview](https://learn.microsoft.com/aspnet/core/mvc/overview).
- Microsoft, [EF Core transactions](https://learn.microsoft.com/ef/core/saving/transactions).
- Microsoft, [ASP.NET Core role-based authorization](https://learn.microsoft.com/aspnet/core/security/authorization/roles).
- Microsoft, [SQL Server transaction isolation](https://learn.microsoft.com/sql/t-sql/statements/set-transaction-isolation-level-transact-sql).
- Microsoft, [Introduction to database normalization](https://learn.microsoft.com/office/troubleshoot/access/database-normalization-description).
- [Chart.js documentation](https://www.chartjs.org/docs/).
