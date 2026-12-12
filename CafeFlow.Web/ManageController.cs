using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Web;

public sealed record Module(string Key, string Title, Type Entity, string Roles, string[] Fields, string[] Columns, bool Editable = true, bool Deletable = false);
public sealed record Choice(string Value, string Label);
public sealed record Grid(Module Module, IReadOnlyList<Record> Rows, string? Query, int Page, IReadOnlyDictionary<string, Dictionary<string, string>> Labels, int? Category = null);
public sealed record Editor(Module Module, Record Row, IReadOnlyDictionary<string, Choice[]> Choices);

[Authorize]
[Route("manage/{key}")]
public class ManageController(Store db, IWebHostEnvironment env) : Controller
{
    private const string CustomerRoles = Roles.Sales;
    public static readonly Module[] Modules =
    [
        Define<Category>("categories", "Product categories", Roles.Management, "Name", deletable: true),
        Define<Product>("products", "Products", Roles.Management, "Name Sku Barcode Description CategoryId PurchasePrice SellingPrice MinimumStock Active", "Name Sku CategoryId PurchasePrice SellingPrice Stock MinimumStock Active"),
        Define<Customer>("customers", "Customers", CustomerRoles, "Name Phone Email Feedback", "Name Phone Email Points"),
        Define<CafeTable>("tables", "Cafe tables", Roles.TableAccess, "Name Capacity Status"),
        Define<Reservation>("reservations", "Reservations", Roles.TableAccess, "CafeTableId CustomerId StartsUtc Guests Status"),
        Define<Employee>("employees", "Employees", Roles.Management, "Name Designation Phone Salary UserId Active"),
        Define<Attendance>("attendance", "Attendance", Roles.Management, "EmployeeId WorkDate Present"),
        Define<Supplier>("suppliers", "Suppliers", Roles.Stock, "Name Phone Email Address"),
        Define<Purchase>("purchases", "Stock purchases", Roles.Stock, "SupplierId ProductId Quantity UnitCost", "SupplierId ProductId Quantity UnitCost CreatedUtc"),
        Define<SupplierPayment>("supplier-payments", "Supplier payments", Roles.Stock, "PurchaseId Amount Method", "PurchaseId Amount Method CreatedUtc"),
        Define<InventoryMovement>("stock", "Stock movement ledger", Roles.Stock, "ProductId Quantity Reason", "ProductId Quantity Balance Kind Reason Actor CreatedUtc"),
        Define<PriceChange>("prices", "Product price history", Roles.Management, "", "ProductId PurchasePrice SellingPrice Actor CreatedUtc", false),
        Define<LoyaltyMovement>("loyalty", "Loyalty ledger", Roles.Management, "", "CustomerId OrderId Points Reason CreatedUtc", false),
        Define<ExpenseCategory>("expense-categories", "Expense categories", Roles.Management, "Name", deletable: true),
        Define<Expense>("expenses", "Expenses", Roles.Management, "ExpenseCategoryId Description Amount ExpenseDate Method", "ExpenseCategoryId Description Amount ExpenseDate Method Actor"),
        Define<Settings>("settings", "Business settings", Roles.Admin, "Name Currency TaxPercent ServicePercent MaxDiscountPercent SpendPerPoint PointValue TimezoneMinutes"),
        Define<Audit>("audit", "Activity log", Roles.Management, "", "Actor Action CreatedUtc", false)
    ];
    private static readonly HashSet<string> AppendOnly = ["purchases", "supplier-payments", "stock", "expenses"];
    private static Module Define<T>(string key, string title, string roles, string fields, string? columns = null, bool editable = true, bool deletable = false) =>
        new(key, title, typeof(T), roles, fields.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            (columns ?? fields).Split(' ', StringSplitOptions.RemoveEmptyEntries), editable, deletable);
    private Module? Get(string key) => Modules.SingleOrDefault(x => x.Key == key);
    private bool Can(Module module) => module.Roles.Split(',').Any(User.IsInRole);
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("")]
    public async Task<IActionResult> Index(string key, string? q, int page = 1, int? category = null)
    {
        var module = Get(key);
        if (module is null) return NotFound();
        if (!Can(module)) return Forbid();
        page = Math.Clamp(page, 1, 100000);
        var query = Query(key);
        if (!string.IsNullOrWhiteSpace(q))
        {
            if (key == "products") query = db.Products.Where(p => p.Name.Contains(q) || p.Sku.Contains(q) || p.Barcode == q);
            else if (key == "customers") query = db.Customers.Where(p => p.Name.Contains(q) || (p.Phone != null && p.Phone.Contains(q)) || (p.Email != null && p.Email.Contains(q)));
            else if (typeof(NamedRecord).IsAssignableFrom(module.Entity)) query = query.Cast<NamedRecord>().Where(x => x.Name.Contains(q));
            else if (int.TryParse(q, out var id)) query = query.Where(x => x.Id == id);
            else if (key == "audit") query = db.AuditLogs.Where(x => x.Action.Contains(q));
            else if (key == "expenses") query = db.Expenses.Where(x => x.Description.Contains(q));
            else query = query.Where(x => false);
        }
        if (key == "products" && category.HasValue)
            query = query.Cast<Product>().Where(x => x.CategoryId == category.Value);
        var rows = await query.AsNoTracking().OrderByDescending(x => x.Id).Skip((page - 1) * 30).Take(30).ToListAsync();
        var choices = await ChoicesFor(module.Columns.Concat(module.Fields));
        var labels = choices.ToDictionary(k => k.Key, k => k.Value.ToDictionary(c => c.Value, c => c.Label));
        return View(new Grid(module, rows, q, page, labels, category));
    }

    [HttpGet("edit/{id:int?}")]
    public async Task<IActionResult> Edit(string key, int id = 0)
    {
        var module = Get(key);
        if (module is null) return NotFound();
        if (!Can(module)) return Forbid();
        if (!CanEdit(module, id)) return BadRequest();
        var row = id == 0 ? (Record)Activator.CreateInstance(module.Entity)! : await Query(key).SingleOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        return View(new Editor(module, row, await ChoicesFor(module.Fields)));
    }

    [HttpPost("edit/{id:int?}"), RequestSizeLimit(3_200_000)]
    public async Task<IActionResult> Save(string key, int id = 0, IFormFile? image = null)
    {
        var module = Get(key);
        if (module is null) return NotFound();
        if (!Can(module)) return Forbid();
        if (!CanEdit(module, id)) return BadRequest();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var row = id == 0 ? (Record)Activator.CreateInstance(module.Entity)! : await Query(key).SingleOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        var product = row as Product;
        var previousPrice = (product?.PurchasePrice, product?.SellingPrice);
        var originalTable = (row as CafeTable)?.Status;
        var choices = await ChoicesFor(module.Fields);
        var form = await Request.ReadFormAsync();
        foreach (var name in module.Fields)
        {
            var field = module.Entity.GetProperty(name)!;
            var raw = form[name].ToString().Trim();
            try
            {
                if (choices.TryGetValue(name, out var available) && raw.Length > 0 && !available.Any(c => c.Value == raw))
                    throw new FormatException();
                field.SetValue(row, Parse(field, raw));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
            { ModelState.AddModelError(name, $"Enter a valid value for {Label(name)}."); }
        }
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(row, new ValidationContext(row), errors, true);
        foreach (var error in errors) ModelState.AddModelError("", error.ErrorMessage ?? "Invalid form.");
        string? storedImage = null;
        try
        {
            if (!ModelState.IsValid) return View("Edit", new Editor(module, row, choices));
            if (row is CafeTable table && (originalTable == TableStatus.Occupied || table.Status == TableStatus.Occupied) && originalTable != table.Status)
                throw new BusinessException("The POS and kitchen workflow control table occupancy.");
            await ApplyRules(row);
            if (product is not null)
            {
                if (image is { Length: > 0 })
                {
                    storedImage = await StoreImage(image);
                    product.ImagePath = "/uploads/" + Path.GetFileName(storedImage);
                }
                if (id == 0 || previousPrice != (product.PurchasePrice, product.SellingPrice))
                    db.Add(new PriceChange { Product = product, PurchasePrice = product.PurchasePrice, SellingPrice = product.SellingPrice, Actor = Actor });
            }
            if (id == 0) db.Add(row);
            await db.SaveChangesAsync();
            db.Add(new Audit { Actor = Actor, Action = $"{(id == 0 ? "Created" : "Updated")} {key} #{row.Id}" });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Success"] = "Changes saved.";
        }
        catch (Exception ex) when (ex is BusinessException or DbUpdateException or OverflowException || PosController.IsConflict(ex))
        {
            if (storedImage is not null) System.IO.File.Delete(storedImage);
            ModelState.AddModelError("", ex is BusinessException ? ex.Message : "The change conflicts with existing data. Check values or refresh and retry.");
            return View("Edit", new Editor(module, row, choices));
        }
        return RedirectToAction(nameof(Index), new { key });
    }

    [HttpPost("delete/{id:int}")]
    public async Task<IActionResult> Delete(string key, int id)
    {
        var module = Get(key);
        if (module is null) return NotFound();
        if (!Can(module)) return Forbid();
        if (!module.Deletable && key != "products") return BadRequest();
        var row = await Query(key).SingleOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (row is Product product) product.Active = false;
        else db.Remove(row);
        db.Add(new Audit { Actor = Actor, Action = $"Removed {key} #{id} from active use" });
        try { await db.SaveChangesAsync(); TempData["Success"] = "Record removed from active use."; }
        catch (DbUpdateException) { TempData["Error"] = "This record is referenced by existing transactions."; }
        return RedirectToAction(nameof(Index), new { key });
    }

    [HttpGet("customer/{id:int}")]
    public async Task<IActionResult> CustomerProfile(string key, int id)
    {
        if (key != "customers") return NotFound();
        if (!Can(Get(key)!)) return Forbid();
        var customer = await db.Customers.FindAsync(id);
        if (customer is null) return NotFound();
        ViewBag.Spending = await db.Orders.Where(x => x.CustomerId == id && x.RefundedUtc == null).SumAsync(x => x.Total);
        var history = db.Orders.Where(x => x.CustomerId == id);
        if (!User.IsInRole(Roles.Manager) && !User.IsInRole(Roles.Admin)) history = history.Where(x => x.CashierId == Actor);
        ViewBag.Orders = await history.OrderByDescending(x => x.Id).Take(100).ToListAsync();
        return View(customer);
    }

    private bool CanEdit(Module m, int id) => m.Editable && !(id > 0 && AppendOnly.Contains(m.Key)) && !(m.Key == "settings" && id != 1);

    private IQueryable<Record> Query(string key) => key switch
    {
        "categories" => db.Categories, "products" => db.Products, "customers" => db.Customers,
        "tables" => db.CafeTables, "reservations" => db.Reservations, "employees" => db.Employees,
        "attendance" => db.Attendance, "suppliers" => db.Suppliers, "purchases" => db.Purchases,
        "supplier-payments" => db.SupplierPayments, "stock" => db.InventoryTransactions,
        "prices" => db.PriceChanges, "loyalty" => db.LoyaltyTransactions, "expense-categories" => db.ExpenseCategories,
        "expenses" => db.Expenses, "settings" => db.SystemSettings, "audit" => db.AuditLogs,
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    private async Task ApplyRules(Record row)
    {
        switch (row)
        {
            case Expense expense:
                expense.Amount = Pricing.Round(expense.Amount);
                expense.Actor = Actor;
                break;
            case Product product:
                product.Sku = product.Sku.ToUpperInvariant();
                product.PurchasePrice = Pricing.Round(product.PurchasePrice);
                product.SellingPrice = Pricing.Round(product.SellingPrice);
                break;
            case Settings settings:
                if (await db.Orders.AnyAsync(o => o.Currency != settings.Currency))
                    throw new BusinessException("Currency is locked after the first sale.");
                break;
            case Purchase purchase:
                if (purchase.Quantity is < 1 or > 1000000 || purchase.UnitCost is < 0 or > 10000000)
                    throw new BusinessException("Enter a positive quantity and valid unit cost.");
                var incoming = await db.Products.FindAsync(purchase.ProductId) ?? throw new BusinessException("Select a product.");
                purchase.UnitCost = Pricing.Round(purchase.UnitCost);
                purchase.Actor = Actor;
                var balance = checked(incoming.Stock + purchase.Quantity);
                incoming.PurchasePrice = Pricing.Round((incoming.Stock * incoming.PurchasePrice + purchase.Quantity * purchase.UnitCost) / balance);
                db.Add(new PriceChange { Product = incoming, PurchasePrice = incoming.PurchasePrice, SellingPrice = incoming.SellingPrice, Actor = Actor });
                incoming.Stock = balance;
                db.Add(new InventoryMovement { Product = incoming, Balance = balance, Quantity = purchase.Quantity,
                    Kind = MovementKind.Purchase, Actor = Actor, Reason = $"Purchase from supplier #{purchase.SupplierId}" });
                break;
            case SupplierPayment payment:
                var invoice = await db.Purchases.FindAsync(payment.PurchaseId) ?? throw new BusinessException("Select a purchase.");
                var paid = await db.SupplierPayments.Where(x => x.PurchaseId == invoice.Id).SumAsync(x => x.Amount);
                if (payment.Amount <= 0 || payment.Amount != Pricing.Round(payment.Amount) || payment.Amount > invoice.Quantity * invoice.UnitCost - paid)
                    throw new BusinessException("Payment must be positive and within the outstanding amount.");
                payment.Actor = Actor;
                break;
            case InventoryMovement movement:
                if (movement.Quantity is < -1000000 or > 1000000 or 0 || string.IsNullOrWhiteSpace(movement.Reason) || movement.Reason.Length > 300)
                    throw new BusinessException("Enter a nonzero quantity and a reason of up to 300 characters.");
                var item = await db.Products.FindAsync(movement.ProductId) ?? throw new BusinessException("Select a product.");
                var stock = checked(item.Stock + movement.Quantity);
                if (stock < 0) throw new BusinessException("This adjustment would create negative stock.");
                item.Stock = stock;
                movement.Balance = stock;
                movement.Kind = MovementKind.Adjustment;
                movement.Actor = Actor;
                break;
            case CafeTable cafeTable:
                if (string.IsNullOrWhiteSpace(cafeTable.QrToken))
                    cafeTable.QrToken = Guid.NewGuid().ToString("N")[..16];
                break;
            case Reservation reservation:
                var table = await db.CafeTables.FindAsync(reservation.CafeTableId) ?? throw new BusinessException("Select a table.");
                if (reservation.Guests > table.Capacity || reservation.StartsUtc.Year < 2000 || reservation.StartsUtc.Year > 2100)
                    throw new BusinessException("Check the reservation date and table capacity.");
                if (reservation.Status is ReservationStatus.Booked or ReservationStatus.Seated &&
                    await db.Reservations.AnyAsync(x => x.Id != reservation.Id && x.CafeTableId == table.Id &&
                         (x.Status == ReservationStatus.Booked || x.Status == ReservationStatus.Seated) &&
                         x.StartsUtc > reservation.StartsUtc.AddHours(-2) && x.StartsUtc < reservation.StartsUtc.AddHours(2)))
                    throw new BusinessException("This reservation overlaps the table's two-hour booking window.");
                break;
        }
    }

    private async Task<Dictionary<string, Choice[]>> ChoicesFor(IEnumerable<string> fields)
    {
        var choices = new Dictionary<string, Choice[]>();
        foreach (var field in fields.Distinct())
        {
            var values = field switch
            {
                "CategoryId" => await Named(db.Categories), "ExpenseCategoryId" => await Named(db.ExpenseCategories),
                "CustomerId" => await Named(db.Customers), "ProductId" => await Named(db.Products),
                "SupplierId" => await Named(db.Suppliers), "CafeTableId" => await Named(db.CafeTables),
                "EmployeeId" => await Named(db.Employees),
                "UserId" or "Actor" => (await db.Users.OrderBy(x => x.Email).Select(x => new { x.Id, x.Email }).ToListAsync())
                    .Select(x => new Choice(x.Id, x.Email ?? x.Id)).ToArray(),
                "PurchaseId" => (await db.Purchases.OrderByDescending(x => x.Id).Include(x => x.Supplier)
                    .Select(x => new { x.Id, Supplier = x.Supplier.Name, Total = x.Quantity * x.UnitCost, Paid = db.SupplierPayments.Where(p => p.PurchaseId == x.Id).Sum(p => p.Amount) }).ToListAsync())
                    .Select(x => new Choice(x.Id.ToString(), $"#{x.Id} · {x.Supplier} · due {x.Total - x.Paid:N2}")).ToArray(),
                _ => null
            };
            if (values is not null) choices[field] = values;
        }
        return choices;
    }

    private static async Task<Choice[]> Named<T>(IQueryable<T> rows) where T : NamedRecord =>
        (await rows.OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync())
            .Select(x => new Choice(x.Id.ToString(), x.Name)).ToArray();

    private async Task<string> StoreImage(IFormFile image)
    {
        if (image.Length is < 8 or > 3_000_000) throw new BusinessException("Use a JPG or PNG of up to 3 MB.");
        await using var source = image.OpenReadStream();
        var header = new byte[8];
        await source.ReadExactlyAsync(header);
        var extension = header.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? ".png" :
            header[0] == 255 && header[1] == 216 && header[2] == 255 ? ".jpg" : null;
        if (extension is null) throw new BusinessException("Upload a valid JPG or PNG image.");
        var directory = Path.Combine(env.WebRootPath, "uploads");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
        try
        {
            await using var output = System.IO.File.Open(path, FileMode.CreateNew);
            await output.WriteAsync(header);
            await source.CopyToAsync(output);
            return path;
        }
        catch { System.IO.File.Delete(path); throw; }
    }

    private static object? Parse(PropertyInfo field, string raw)
    {
        var type = field.PropertyType;
        if (type == typeof(string)) return raw.Length == 0 ? null : raw;
        if (type == typeof(bool)) return raw == "true";
        if (type == typeof(DateOnly)) return DateOnly.ParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (type == typeof(DateTime)) return DateTime.SpecifyKind(DateTime.ParseExact(raw, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), DateTimeKind.Utc);
        if (type.IsEnum)
        {
            var parsed = Enum.Parse(type, raw);
            if (!Enum.IsDefined(type, parsed)) throw new FormatException();
            return parsed;
        }
        return Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);
    }

    public static string Label(string field) =>
        System.Text.RegularExpressions.Regex.Replace(field, "(?<=[a-z])([A-Z])", " $1").Replace(" Id", "").Replace("Utc", "UTC");
}
