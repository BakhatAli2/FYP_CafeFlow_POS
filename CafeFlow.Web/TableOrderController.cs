using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Web;

[AllowAnonymous]
public class TableOrderController(Store db, ISales sales) : Controller
{
    [HttpGet("/order/{token}")]
    public async Task<IActionResult> Menu(string token, CancellationToken ct)
    {
        var table = await db.CafeTables.AsNoTracking().SingleOrDefaultAsync(t => t.QrToken == token, ct);
        if (table is null)
        {
            Response.StatusCode = 404;
            return View("Unavailable");
        }

        var settings = await db.SystemSettings.AsNoTracking().SingleAsync(ct);
        var products = await db.Products.AsNoTracking()
            .Where(p => p.Active)
            .OrderBy(p => p.Category.Name).ThenBy(p => p.Name)
            .Select(p => new ProductCard(p.Id, p.Name, p.Sku, p.Barcode, p.Category.Name, p.ImagePath, p.SellingPrice, p.Stock))
            .ToListAsync(ct);

        ViewBag.Table = table;
        ViewBag.Products = products;
        ViewBag.ActiveOrders = await LoadTableStatus(table.Id, ct);
        return View(settings);
    }

    [HttpPost("/api/table-orders/{token}")]
    public async Task<IActionResult> Submit(string token, [FromBody] TableOrderInput? input, CancellationToken ct)
    {
        if (input is null || !ModelState.IsValid)
            return BadRequest(new { message = "Check your selected items and try again." });

        try
        {
            var id = await sales.SubmitTableOrder(
                new TableOrderRequest(input.RequestId, token, input.GuestName, input.Notes, input.Items), ct);
            return Ok(new { id, message = "Order sent to waiter for confirmation." });
        }
        catch (BusinessException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception ex) when (PosController.IsConflict(ex))
        { return Conflict(new { message = "Menu stock changed while submitting. Please retry." }); }
    }

    [HttpGet("/api/table-orders/{token}/status")]
    public async Task<IActionResult> Status(string token, CancellationToken ct)
    {
        var table = await db.CafeTables.AsNoTracking().SingleOrDefaultAsync(t => t.QrToken == token, ct);
        if (table is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return Json(await LoadTableStatus(table.Id, ct));
    }

    private async Task<List<TableOrderStatusDto>> LoadTableStatus(int tableId, CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-30);
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CafeTableId == tableId &&
                        o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded &&
                        (o.Status != OrderStatus.Completed || (o.ClosedUtc != null && o.ClosedUtc >= cutoff)))
            .Include(o => o.Items)
            .OrderByDescending(o => o.Id)
            .Take(10)
            .ToListAsync(ct);

        return orders.Select(o => new TableOrderStatusDto(
            o.Id,
            o.Number,
            o.Status.ToString(),
            o.IsPaid,
            o.Total,
            o.Currency,
            o.CreatedUtc,
            o.Notes,
            o.Items.Select(i => new TableOrderItemStatusDto(i.ProductName, i.Quantity, i.Status.ToString())).ToList()
        )).ToList();
    }
}

public sealed record TableOrderInput(Guid RequestId, string? GuestName, string? Notes, CartLine[] Items);
public sealed record TableOrderItemStatusDto(string ProductName, int Quantity, string Status);
public sealed record TableOrderStatusDto(int Id, string Number, string Status, bool IsPaid, decimal Total, string Currency, DateTime CreatedUtc, string? Notes, List<TableOrderItemStatusDto> Items);
