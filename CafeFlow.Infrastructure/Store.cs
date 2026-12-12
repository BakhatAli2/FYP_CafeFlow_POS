using CafeFlow.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Infrastructure;

public class Store(DbContextOptions<Store> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<CafeTable> CafeTables => Set<CafeTable>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<InventoryMovement> InventoryTransactions => Set<InventoryMovement>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<LoyaltyMovement> LoyaltyTransactions => Set<LoyaltyMovement>();
    public DbSet<PriceChange> PriceChanges => Set<PriceChange>();
    public DbSet<Settings> SystemSettings => Set<Settings>();
    public DbSet<Audit> AuditLogs => Set<Audit>();

    protected override void ConfigureConventions(ModelConfigurationBuilder conventions) =>
        conventions.Properties<decimal>().HavePrecision(19, 2);

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        foreach (var foreignKey in b.Model.GetEntityTypes().Where(e => typeof(Record).IsAssignableFrom(e.ClrType))
                     .SelectMany(e => e.GetForeignKeys()))
            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        b.Entity<Employee>().HasOne<IdentityUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Employee>().HasIndex(e => e.UserId).IsUnique();
        b.Entity<Category>().HasIndex(e => e.Name).IsUnique();
        b.Entity<ExpenseCategory>().HasIndex(e => e.Name).IsUnique();
        b.Entity<CafeTable>().HasIndex(e => e.Name).IsUnique();
        b.Entity<CafeTable>().HasIndex(e => e.QrToken).IsUnique();
        b.Entity<Product>().HasIndex(e => e.Sku).IsUnique();
        b.Entity<Product>().HasIndex(e => e.Barcode).IsUnique();
        b.Entity<Product>().ToTable(t => t.HasCheckConstraint("CK_Product_Values", "[Stock] >= 0 AND [MinimumStock] >= 0 AND [SellingPrice] > 0 AND [PurchasePrice] >= 0"));
        b.Entity<Purchase>().ToTable(t => t.HasCheckConstraint("CK_Purchase_Values", "[Quantity] > 0 AND [UnitCost] >= 0"));
        b.Entity<Payment>().ToTable(t => t.HasCheckConstraint("CK_Payment_Amount", "[Amount] > 0"));
        b.Entity<Order>().HasIndex(e => e.Number).IsUnique();
        b.Entity<Order>().HasIndex(e => e.RequestId).IsUnique();
        b.Entity<Order>().HasIndex(e => e.CreatedUtc);
        b.Entity<Order>().HasIndex(e => e.RefundedUtc);
        b.Entity<Order>().HasIndex(e => new { e.Status, e.CreatedUtc });
        b.Entity<Order>().HasIndex(e => e.SettlementGroupId);
        b.Entity<Order>().HasIndex(e => e.IsPaid);
        b.Entity<Order>().Property(e => e.IsPaid).HasDefaultValue(true);
        b.Entity<Reservation>().HasIndex(e => new { e.CafeTableId, e.StartsUtc });
        b.Entity<Attendance>().HasIndex(e => new { e.EmployeeId, e.WorkDate }).IsUnique();
        b.Entity<InventoryMovement>().HasIndex(e => new { e.ProductId, e.CreatedUtc });
        b.Entity<Settings>().HasData(new Settings { Id = 1, Name = "CafeFlow" });
        b.Entity<Category>().HasData(new Category { Id = 1, Name = "Coffee" }, new Category { Id = 2, Name = "Bakery" }, new Category { Id = 3, Name = "Cold Drinks" });
        b.Entity<ExpenseCategory>().HasData(new ExpenseCategory { Id = 1, Name = "Utilities" }, new ExpenseCategory { Id = 2, Name = "Rent" }, new ExpenseCategory { Id = 3, Name = "Payroll" });
    }
}
