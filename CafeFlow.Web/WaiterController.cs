using System.Security.Claims;
using System.Text;
using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace CafeFlow.Web;

public sealed record WaiterTableSummary(CafeTable Table, int OpenOrders, int PendingWaiterCount, int ReadyCount, decimal UnpaidTotal);
public sealed record WaiterBoardModel(
    string Currency,
    List<Order> PendingWaiter,
    List<Order> InKitchen,
    List<Order> ReadyToServe,
    List<Order> ServedActive,
    List<WaiterTableSummary> Tables);
public sealed record TableQrCard(CafeTable Table, string OrderUrl, string SvgDataUri);

[Authorize(Roles = Roles.Service)]
public class WaiterController(Store db, ISales sales) : Controller
{
    public IActionResult Index() => View();

    [HttpGet]
    public async Task<IActionResult> Board(CancellationToken ct)
    {
        var settings = await db.SystemSettings.AsNoTracking().SingleAsync(ct);
        var activeStatuses = new[]
        {
            OrderStatus.PendingWaiter, OrderStatus.Pending, OrderStatus.SentToKitchen,
            OrderStatus.Preparing, OrderStatus.Ready, OrderStatus.Served
        };

        var activeOrders = await db.Orders.AsNoTracking()
            .Where(o => activeStatuses.Contains(o.Status) || (!o.IsPaid && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded))
            .Include(o => o.Items)
            .Include(o => o.CafeTable)
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.CreatedUtc)
            .Take(250)
            .ToListAsync(ct);

        var tables = await db.CafeTables.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var tableSummaries = tables.Select(t =>
        {
            var tableOrders = activeOrders.Where(o => o.CafeTableId == t.Id).ToList();
            var unpaid = tableOrders.Where(o => !o.IsPaid).Sum(o => o.Total);
            return new WaiterTableSummary(
                t,
                tableOrders.Count,
                tableOrders.Count(o => o.Status == OrderStatus.PendingWaiter),
                tableOrders.Count(o => o.Status == OrderStatus.Ready),
                unpaid);
        }).ToList();

        var model = new WaiterBoardModel(
            settings.Currency,
            activeOrders.Where(o => o.Status == OrderStatus.PendingWaiter).ToList(),
            activeOrders.Where(o => o.Status is OrderStatus.SentToKitchen or OrderStatus.Pending or OrderStatus.Preparing).ToList(),
            activeOrders.Where(o => o.Status == OrderStatus.Ready).ToList(),
            activeOrders.Where(o => o.Status == OrderStatus.Served).ToList(),
            tableSummaries);

        Response.Headers.CacheControl = "no-store";
        return PartialView("_Board", model);
    }

    [HttpPost]
    public async Task<IActionResult> Confirm(int id, bool priority, string? notes, CancellationToken ct)
    {
        try
        {
            await sales.ConfirmTableOrder(id, priority, notes, Actor, DisplayName, ct);
            TempData["Success"] = $"Order #{id} confirmed and sent to kitchen.";
        }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (PosController.IsConflict(ex))
        { TempData["Error"] = "Another operator updated the order. Refresh and try again."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? reason, CancellationToken ct)
    {
        try
        {
            var note = string.IsNullOrWhiteSpace(reason) ? "Declined by waiter" : reason.Trim();
            await sales.Reverse(id, note, true, Actor, ct);
            TempData["Success"] = $"Order #{id} cancelled.";
        }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (PosController.IsConflict(ex))
        { TempData["Error"] = "Another operator updated the order. Refresh and try again."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Serve(int id, CancellationToken ct)
    {
        try
        {
            await sales.ServeOrder(id, Actor, DisplayName, ct);
            TempData["Success"] = $"Order #{id} marked as served.";
        }
        catch (BusinessException ex) { TempData["Error"] = ex.Message; }
        catch (Exception ex) when (PosController.IsConflict(ex))
        { TempData["Error"] = "Another operator updated the order. Refresh and try again."; }
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = Roles.TableAccess), HttpGet]
    public async Task<IActionResult> QrCodes(int? tableId, CancellationToken ct)
    {
        var query = db.CafeTables.AsNoTracking().OrderBy(t => t.Name);
        var tables = tableId.HasValue
            ? await query.Where(t => t.Id == tableId.Value).ToListAsync(ct)
            : await query.ToListAsync(ct);

        var cards = new List<TableQrCard>(tables.Count);
        using var generator = new QRCodeGenerator();
        foreach (var table in tables)
        {
            var url = $"{Request.Scheme}://{Request.Host}/order/{table.QrToken}";
            using var qrData = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            var svgCode = new SvgQRCode(qrData);
            var svg = svgCode.GetGraphic(6, "#0b0d1a", "#ffffff");
            var dataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
            cards.Add(new TableQrCard(table, url, dataUri));
        }

        ViewBag.SelectedTableId = tableId;
        ViewBag.CafeName = (await db.SystemSettings.AsNoTracking().SingleAsync(ct)).Name;
        return View(cards);
    }

    [Authorize(Roles = Roles.Service), HttpPost]
    public async Task<IActionResult> RegenerateQr(int id, CancellationToken ct)
    {
        var table = await db.CafeTables.FindAsync([id], ct);
        if (table is null) return NotFound();
        table.QrToken = Guid.NewGuid().ToString("N")[..16];
        db.Add(new Audit { Actor = Actor, Action = $"Regenerated QR code for table {table.Name}" });
        await db.SaveChangesAsync(ct);
        TempData["Success"] = $"New QR code generated for {table.Name}.";
        return RedirectToAction(nameof(QrCodes), new { tableId = id });
    }

    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string DisplayName => User.Identity?.Name ?? Actor;
}
