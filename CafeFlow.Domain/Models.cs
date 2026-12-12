using System.ComponentModel.DataAnnotations;

namespace CafeFlow.Domain;

public static class Roles
{
    public const string Admin = "Super Admin", Manager = "Manager", Cashier = "Cashier", Kitchen = "Kitchen Staff", Inventory = "Inventory Manager", Waiter = "Waiter";
    public const string Management = Admin + "," + Manager;
    public const string Sales = Management + "," + Cashier;
    public const string Stock = Management + "," + Inventory;
    public const string Preparation = Management + "," + Kitchen;
    public const string Service = Management + "," + Waiter;
    public const string TableAccess = Management + "," + Cashier + "," + Waiter;
    public static readonly string[] All = [Admin, Manager, Cashier, Waiter, Kitchen, Inventory];
}

public enum OrderType { DineIn, Takeaway, Delivery }
public enum OrderSource { Pos = 0, QrTable = 1 }
public enum OrderStatus
{
    Pending = 0,
    Preparing = 1,
    Ready = 2,
    Completed = 3,
    Refunded = 4,
    Cancelled = 5,
    PendingWaiter = 6,
    SentToKitchen = 7,
    Served = 8
}
public enum Tender { Cash, Card, MobileWallet, BankTransfer }
public enum MovementKind { Sale, Refund, Purchase, Adjustment }
public enum TableStatus { Available, Occupied, Reserved }
public enum ReservationStatus { Booked, Seated, Cancelled, Completed }

public abstract class Record
{
    public int Id { get; set; }
}
public abstract class NamedRecord : Record
{
    [Required, StringLength(120)] public string Name { get; set; } = "";
    public override string ToString() => Name;
}
public class Category : NamedRecord { }
public class ExpenseCategory : NamedRecord { }
public class Product : NamedRecord
{
    [Required, StringLength(40)] public string Sku { get; set; } = "";
    [StringLength(64)] public string? Barcode { get; set; }
    [StringLength(500)] public string? Description { get; set; }
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    [StringLength(160)] public string? ImagePath { get; set; }
    [Range(0, 10000000)] public decimal PurchasePrice { get; set; }
    [Range(0.01, 10000000)] public decimal SellingPrice { get; set; }
    public int Stock { get; set; }
    [Range(0, 10000000)] public int MinimumStock { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
public class Customer : NamedRecord
{
    [Phone, StringLength(40)] public string? Phone { get; set; }
    [EmailAddress, StringLength(160)] public string? Email { get; set; }
    [StringLength(500)] public string? Feedback { get; set; }
    public int Points { get; set; }
}
public class Supplier : NamedRecord
{
    [Phone, StringLength(40)] public string? Phone { get; set; }
    [EmailAddress, StringLength(160)] public string? Email { get; set; }
    [StringLength(300)] public string? Address { get; set; }
}
public class Employee : NamedRecord
{
    [Required, StringLength(80)] public string Designation { get; set; } = "";
    [Phone, StringLength(40)] public string? Phone { get; set; }
    [Range(0, 100000000)] public decimal Salary { get; set; }
    [StringLength(450)] public string? UserId { get; set; }
    public bool Active { get; set; } = true;
}
public class Attendance : Record
{
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly WorkDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public bool Present { get; set; } = true;
}
public class CafeTable : NamedRecord
{
    [Range(1, 100)] public int Capacity { get; set; } = 4;
    public TableStatus Status { get; set; }
    [Required, StringLength(64)] public string QrToken { get; set; } = Guid.NewGuid().ToString("N")[..16];
}
public class Reservation : Record
{
    public int CafeTableId { get; set; }
    public CafeTable CafeTable { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DateTime StartsUtc { get; set; } = DateTime.UtcNow.AddHours(1);
    [Range(1, 100)] public int Guests { get; set; } = 1;
    public ReservationStatus Status { get; set; }
}
public class Expense : Record
{
    public int ExpenseCategoryId { get; set; }
    public ExpenseCategory ExpenseCategory { get; set; } = null!;
    [Required, StringLength(300)] public string Description { get; set; } = "";
    [Range(0.01, 100000000)] public decimal Amount { get; set; }
    public DateOnly ExpenseDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public Tender Method { get; set; }
    [StringLength(450)] public string Actor { get; set; } = "";
}
public class Settings : NamedRecord
{
    [StringLength(12), Required] public string Currency { get; set; } = "PKR";
    [Range(0, 100)] public decimal TaxPercent { get; set; }
    [Range(0, 100)] public decimal ServicePercent { get; set; }
    [Range(0, 100)] public decimal MaxDiscountPercent { get; set; } = 15;
    [Range(0, 100000)] public decimal SpendPerPoint { get; set; } = 100;
    [Range(0, 10000)] public decimal PointValue { get; set; } = 1;
    [Range(-720, 840)] public int TimezoneMinutes { get; set; } = 300;
}
public class Order : Record
{
    [Required, StringLength(40)] public string Number { get; set; } = "";
    public Guid RequestId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? WaiterConfirmedUtc { get; set; }
    public DateTime? SentToKitchenUtc { get; set; }
    public DateTime? PreparingUtc { get; set; }
    public DateTime? ReadyUtc { get; set; }
    public DateTime? ServedUtc { get; set; }
    public DateTime? PaidUtc { get; set; }
    public DateTime? ClosedUtc { get; set; }
    public DateTime? RefundedUtc { get; set; }
    public OrderType Type { get; set; }
    public OrderSource Source { get; set; } = OrderSource.Pos;
    public OrderStatus Status { get; set; }
    public bool IsPaid { get; set; } = true;
    public Guid? SettlementGroupId { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? CafeTableId { get; set; }
    public CafeTable? CafeTable { get; set; }
    [StringLength(450)] public string CashierId { get; set; } = "";
    [StringLength(160)] public string CashierName { get; set; } = "";
    [StringLength(450)] public string? WaiterId { get; set; }
    [StringLength(160)] public string? WaiterName { get; set; }
    [StringLength(120)] public string? GuestName { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    [StringLength(500)] public string? RefundReason { get; set; }
    [StringLength(12)] public string Currency { get; set; } = "";
    public bool Priority { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Service { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public decimal Cost { get; set; }
    public int EarnedPoints { get; set; }
    public int RedeemedPoints { get; set; }
    public List<OrderItem> Items { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}
public class OrderItem : Record
{
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    [StringLength(120)] public string ProductName { get; set; } = "";
    [StringLength(120)] public string CategoryName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public DateTime? PreparingUtc { get; set; }
    public DateTime? ReadyUtc { get; set; }
    public DateTime? ServedUtc { get; set; }
}
public class Payment : Record
{
    public int OrderId { get; set; }
    public Tender Method { get; set; }
    public decimal Amount { get; set; }
    [StringLength(120)] public string? Reference { get; set; }
    public bool Reversal { get; set; }
    public DateTime CreatedUtc { get; set; }
}
public class InventoryMovement : Record
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
    public int Balance { get; set; }
    public MovementKind Kind { get; set; }
    public int? OrderId { get; set; }
    public Order? Order { get; set; }
    [StringLength(300)] public string Reason { get; set; } = "";
    [StringLength(450)] public string Actor { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
public class Purchase : Record
{
    public int SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    [StringLength(450)] public string Actor { get; set; } = "";
}
public class SupplierPayment : Record
{
    public int PurchaseId { get; set; }
    public Purchase Purchase { get; set; } = null!;
    public decimal Amount { get; set; }
    public Tender Method { get; set; }
    [StringLength(450)] public string Actor { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
public class LoyaltyMovement : Record
{
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int Points { get; set; }
    [StringLength(60)] public string Reason { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
public class PriceChange : Record
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal PurchasePrice { get; set; }
    public decimal SellingPrice { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    [StringLength(450)] public string Actor { get; set; } = "";
}
public class Audit : Record
{
    [StringLength(450)] public string Actor { get; set; } = "";
    [StringLength(300)] public string Action { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
