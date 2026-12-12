using System.Security.Claims;
using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Web;

[Authorize(Roles = Roles.Sales)]
public class PosController(Store db, ISales sales) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? tableId = null, CancellationToken ct = default)
    {
        ViewBag.Products = await Catalog().ToListAsync(ct);
        ViewBag.Customers = await db.Customers.OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Points }).ToListAsync(ct);
        ViewBag.Tables = await db.CafeTables.Where(x => x.Status == TableStatus.Available).OrderBy(x => x.Name).ToListAsync(ct);
        ViewBag.OpenTableBills = await LoadOpenTableBills(ct);
        ViewBag.SelectedTableId = tableId;
        return View(await db.SystemSettings.SingleAsync(ct));
    }

    [HttpGet("/api/products")]
    public async Task<IActionResult> Products(string? q, CancellationToken ct) =>
        Json(await Catalog(q).Take(100).ToListAsync(ct));

    [HttpGet("/api/pos/table-orders")]
    public async Task<IActionResult> TableOrders(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Json(await LoadOpenTableBills(ct));
    }

    [HttpPost("/api/orders")]
    public async Task<IActionResult> Checkout([FromBody] CheckoutRequest? request, CancellationToken ct)
    {
        if (request is null || !ModelState.IsValid) return BadRequest(new { message = "Checkout data is invalid." });
        try
        {
            var id = await sales.Checkout(request, Actor, User.Identity?.Name ?? Actor, ct);
            return Ok(new { id, url = Url.Action(nameof(Receipt), new { id }) });
        }
        catch (BusinessException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception ex) when (IsConflict(ex))
        { return Conflict(new { message = "Another transaction changed this data. Retry using the same cart." }); }
    }

    [HttpPost("/api/orders/settle-table")]
    public async Task<IActionResult> SettleTable([FromBody] SettleTableRequest? request, CancellationToken ct)
    {
        if (request is null || !ModelState.IsValid) return BadRequest(new { message = "Table settlement data is invalid." });
        try
        {
            var id = await sales.SettleTable(request, Actor, User.Identity?.Name ?? Actor, ct);
            return Ok(new { id, url = Url.Action(nameof(Receipt), new { id }) });
        }
        catch (BusinessException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception ex) when (IsConflict(ex))
        { return Conflict(new { message = "Another transaction changed this table order. Refresh and try again." }); }
    }

    [HttpGet]
    public async Task<IActionResult> History(string? q, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Query = q;
        ViewBag.Page = Math.Clamp(page, 1, 100000);
        IQueryable<Order> orders = db.Orders.AsNoTracking();
        if (!User.IsInRole(Roles.Manager) && !User.IsInRole(Roles.Admin)) orders = orders.Where(x => x.CashierId == Actor);
        if (!string.IsNullOrWhiteSpace(q)) orders = orders.Where(x => x.Number.Contains(q));
        return View(await orders.OrderByDescending(x => x.Id).Skip(((int)ViewBag.Page - 1) * 30).Take(30).ToListAsync(ct));
    }

    [HttpGet]
    public async Task<IActionResult> Receipt(int id, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.Items).Include(o => o.Payments).Include(o => o.Customer).Include(o => o.CafeTable)
            .AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return NotFound();
        if (!User.IsInRole(Roles.Manager) && !User.IsInRole(Roles.Admin) && order.CashierId != Actor) return Forbid();
        ViewBag.Settings = await db.SystemSettings.SingleAsync(ct);
        ViewBag.GroupOrders = order.SettlementGroupId.HasValue
            ? await db.Orders.Include(o => o.Items).Include(o => o.Payments).AsNoTracking().AsSplitQuery()
                .Where(o => o.SettlementGroupId == order.SettlementGroupId).OrderBy(o => o.Id).ToListAsync(ct)
            : new List<Order> { order };
        return View(order);
    }

    [HttpPost, Authorize(Roles = Roles.Management)]
    public async Task<IActionResult> Reverse(int id, string reason, bool cancel, CancellationToken ct)
    {
        try { await sales.Reverse(id, reason, cancel, Actor, ct); TempData["Success"] = "Order reversed."; }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (IsConflict(ex)) { TempData["Error"] = "Concurrent update. Refresh and try again."; }
        return RedirectToAction(nameof(Receipt), new { id });
    }

    private async Task<List<OpenTableBillDto>> LoadOpenTableBills(CancellationToken ct)
    {
        var unpaid = await db.Orders.AsNoTracking()
            .Where(o => o.CafeTableId.HasValue && !o.IsPaid &&
                        o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded)
            .Include(o => o.CafeTable)
            .Include(o => o.Items)
            .OrderBy(o => o.CafeTable!.Name).ThenBy(o => o.Id)
            .ToListAsync(ct);

        return unpaid.GroupBy(o => new { Id = o.CafeTableId!.Value, Name = o.CafeTable!.Name })
            .Select(g => new OpenTableBillDto(
                g.Key.Id,
                g.Key.Name,
                g.Sum(o => o.Total),
                g.Select(o => new OpenTableOrderDto(
                    o.Id,
                    o.Number,
                    o.Status,
                    o.CreatedUtc,
                    o.GuestName,
                    o.Notes,
                    o.Priority,
                    o.Total,
                    o.Items.Select(i => new OpenTableItemDto(i.ProductId, i.ProductName, i.Quantity, i.UnitPrice, i.Status)).ToList()
                )).ToList()))
            .ToList();
    }

    private IQueryable<ProductCard> Catalog(string? q = null)
    {
        var products = db.Products.AsNoTracking().Where(p => p.Active);
        if (!string.IsNullOrWhiteSpace(q))
            products = products.Where(p => p.Name.Contains(q) || p.Sku.Contains(q) || p.Barcode == q);
        return products.OrderBy(p => p.Name).Select(p => new ProductCard(p.Id, p.Name, p.Sku,
            p.Barcode, p.Category.Name, p.ImagePath, p.SellingPrice, p.Stock));
    }
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    internal static bool IsConflict(Exception ex) =>
        (ex as Microsoft.Data.SqlClient.SqlException ?? ex.InnerException as Microsoft.Data.SqlClient.SqlException)?.Number is 1205 or 2601 or 2627;
}
public sealed record ProductCard(int Id, string Name, string Sku, string? Barcode, string Category, string? ImagePath, decimal SellingPrice, int Stock);
public sealed record OpenTableItemDto(int ProductId, string ProductName, int Quantity, decimal UnitPrice, OrderStatus Status);
public sealed record OpenTableOrderDto(int OrderId, string Number, OrderStatus Status, DateTime CreatedUtc, string? GuestName, string? Notes, bool Priority, decimal Total, List<OpenTableItemDto> Items);
public sealed record OpenTableBillDto(int TableId, string TableName, decimal UnpaidTotal, List<OpenTableOrderDto> Orders);

[Authorize(Roles = Roles.Preparation)]
public class KitchenController(Store db, ISales sales) : Controller
{
    public IActionResult Index() => View();

    public async Task<IActionResult> Board(CancellationToken ct)
    {
        var recent = DateTime.UtcNow.AddHours(-12);
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Pending || o.Status == OrderStatus.SentToKitchen ||
                        o.Status == OrderStatus.Preparing || o.Status == OrderStatus.Ready ||
                        o.Status == OrderStatus.Served ||
                        (o.Status == OrderStatus.Completed && o.ClosedUtc >= recent))
            .Include(o => o.Items).Include(o => o.CafeTable)
            .OrderByDescending(o => o.Priority).ThenBy(o => o.CreatedUtc).Take(250).ToListAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return PartialView("_Board", orders);
    }

    [HttpPost]
    public async Task<IActionResult> Advance(int id, OrderStatus expected, CancellationToken ct)
    {
        try { await sales.Advance(id, expected, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct); }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (PosController.IsConflict(ex)) { TempData["Error"] = "Another operator updated the order."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> AdvanceItem(int orderId, int itemId, OrderStatus expected, CancellationToken ct)
    {
        try { await sales.AdvanceItem(orderId, itemId, expected, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct); }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (PosController.IsConflict(ex)) { TempData["Error"] = "Another operator updated the item."; }
        return RedirectToAction(nameof(Index));
    }
}
