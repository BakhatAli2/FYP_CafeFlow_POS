using System.Globalization;
using System.Text;
using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Web;

public record ReportRow(string Name, int Count, decimal Amount);
public record ReportGrid(string Kind, DateOnly From, DateOnly To, string? Query, string? Sort, int Page, int Pages, IReadOnlyList<ReportRow> Rows);
public record Dashboard(Settings Settings, decimal Today, int Orders, decimal Revenue, decimal Expense, decimal Profit,
    decimal Average, int Products, int Low, List<Order> Recent, List<Payment> Transactions, List<ReportRow> ProductsSold,
    List<ReportRow> RevenueDays, List<ReportRow> Tenders, List<ReportRow> Statuses, List<ReportRow> RevenueWeeks, List<ReportRow> RevenueMonths, decimal Forecast);

[Authorize]
public class HomeController(Store db) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!User.IsInRole(Roles.Admin) && !User.IsInRole(Roles.Manager))
            return User.IsInRole(Roles.Cashier) ? RedirectToAction("Index", "Pos") :
                User.IsInRole(Roles.Waiter) ? RedirectToAction("Index", "Waiter") :
                User.IsInRole(Roles.Kitchen) ? RedirectToAction("Index", "Kitchen") :
                User.IsInRole(Roles.Inventory) ? Redirect("/manage/stock") : Forbid();
        var settings = await db.SystemSettings.SingleAsync(ct);
        var today = DateTime.UtcNow.AddMinutes(settings.TimezoneMinutes).Date;
        var start = today.AddDays(-29).AddMinutes(-settings.TimezoneMinutes);
        var end = today.AddDays(1).AddMinutes(-settings.TimezoneMinutes);
        var history = today.AddMonths(-11);
        history = new DateTime(history.Year, history.Month, 1).AddMinutes(-settings.TimezoneMinutes);
        var all = await db.Orders.AsNoTracking().Where(o => o.IsPaid &&
            (((o.PaidUtc ?? o.CreatedUtc) >= history && (o.PaidUtc ?? o.CreatedUtc) < end) || (o.RefundedUtc >= history && o.RefundedUtc < end)))
            .Select(o => new { o.Id, SaleUtc = o.PaidUtc ?? o.CreatedUtc, o.RefundedUtc, o.Total, o.Tax, o.Cost, o.PreparingUtc, o.Status }).ToListAsync(ct);
        var events = all.SelectMany(o =>
        {
            var list = new List<(DateTime Date, FinancialEntry Entry)> { (o.SaleUtc, new(o.Total, o.Tax, o.Cost, 1)) };
            if (o.RefundedUtc is DateTime refunded) list.Add((refunded, new(o.Total, o.Tax, o.PreparingUtc == null ? o.Cost : 0, -1)));
            return list;
        }).ToList();
        var month = events.Where(e => e.Date >= start && e.Date < end).Select(e => e.Entry).ToList();
        var todaySales = events.Where(e => e.Date >= end.AddDays(-1) && e.Date < end).Sum(e => e.Entry.Sign * e.Entry.Total);
        var activeSales = all.Where(o => o.SaleUtc >= start && o.SaleUtc < end && o.RefundedUtc == null).ToList();
        var expenseStart = DateOnly.FromDateTime(today.AddDays(-29));
        var expenseEnd = DateOnly.FromDateTime(today);
        var expense = await db.Expenses.Where(x => x.ExpenseDate >= expenseStart && x.ExpenseDate <= expenseEnd).SumAsync(x => x.Amount, ct);
        var days = Enumerable.Range(0, 30).Select(i => Bucket(start.AddDays(i), start.AddDays(i + 1), start.AddDays(i).AddMinutes(settings.TimezoneMinutes).ToString("dd MMM"))).ToList();
        var weeks = Enumerable.Range(0, 4).Select(i =>
        {
            var from = end.AddDays(-28 + i * 7);
            return Bucket(from, from.AddDays(7), from.AddMinutes(settings.TimezoneMinutes).ToString("dd MMM"));
        }).ToList();
        var firstMonth = history.AddMinutes(settings.TimezoneMinutes);
        var months = Enumerable.Range(0, 12).Select(i =>
        {
            var from = firstMonth.AddMonths(i);
            return Bucket(from.AddMinutes(-settings.TimezoneMinutes), from.AddMonths(1).AddMinutes(-settings.TimezoneMinutes), from.ToString("MMM yy"));
        }).ToList();
        var tenders = await db.Payments.Where(p => p.CreatedUtc >= start && p.CreatedUtc < end).GroupBy(p => p.Method)
            .Select(g => new { g.Key, Count = g.Count(), Amount = g.Sum(p => p.Reversal ? -p.Amount : p.Amount) }).ToListAsync(ct);
        var products = await (from item in db.OrderItems join order in db.Orders on item.OrderId equals order.Id
            where order.IsPaid && (order.PaidUtc ?? order.CreatedUtc) >= start && (order.PaidUtc ?? order.CreatedUtc) < end && order.RefundedUtc == null
            group item by item.ProductName into g
            orderby g.Sum(x => x.Quantity) descending
            select new ReportRow(g.Key, g.Sum(x => x.Quantity), g.Sum(x => x.Quantity * x.UnitPrice))).Take(6).ToListAsync(ct);
        return View(new Dashboard(settings, todaySales, all.Count(o => o.SaleUtc >= start && o.SaleUtc < end), Finance.Revenue(month),
            expense, Finance.Profit(month, expense), activeSales.Count == 0 ? 0 : activeSales.Average(x => x.Total),
            await db.Products.CountAsync(x => x.Active, ct), await db.Products.CountAsync(x => x.Active && x.Stock <= x.MinimumStock, ct),
            await db.Orders.OrderByDescending(o => o.Id).Take(7).ToListAsync(ct),
            await db.Payments.OrderByDescending(o => o.Id).Take(7).ToListAsync(ct), products, days,
            tenders.Select(x => new ReportRow(x.Key.ToString(), x.Count, x.Amount)).ToList(),
            all.Where(o => o.SaleUtc >= start && o.SaleUtc < end).GroupBy(o => o.Status)
                .Select(g => new ReportRow(g.Key.ToString(), g.Count(), 0)).ToList(), weeks, months,
            Pricing.Round(days.TakeLast(8).Take(7).Average(d => d.Amount))));

        ReportRow Bucket(DateTime from, DateTime to, string label) => new(label, 0,
            Finance.Revenue(events.Where(e => e.Date >= from && e.Date < to && e.Date < end).Select(e => e.Entry)));
    }

    [AllowAnonymous, IgnoreAntiforgeryToken]
    public IActionResult Error() { Response.StatusCode = 500; return View(); }
}

[Authorize(Roles = Roles.Management + "," + Roles.Inventory)]
public class ReportsController(Store db) : Controller
{
    public static readonly Dictionary<string, string> Kinds = new()
    {
        ["daily"] = "Daily sales", ["weekly"] = "Weekly sales", ["monthly"] = "Monthly sales", ["annual"] = "Annual sales",
        ["product"] = "Product sales", ["category"] = "Category sales", ["cashier"] = "Cashier sales",
        ["payment"] = "Payment methods", ["profit"] = "Profit and loss", ["expense"] = "Expenses",
        ["inventory"] = "Inventory valuation", ["low"] = "Low and out of stock", ["customer"] = "Customer purchases",
        ["supplier"] = "Supplier purchases and amounts due"
    };

    [HttpGet]
    public async Task<IActionResult> Index(string? kind, DateOnly? from, DateOnly? to, string? q, string? sort, int page = 1, string? export = null, CancellationToken ct = default)
    {
        var inventoryOnly = !User.IsInRole(Roles.Manager) && !User.IsInRole(Roles.Admin);
        kind ??= inventoryOnly ? "inventory" : "daily";
        if (!Kinds.TryGetValue(kind, out var title)) return BadRequest("Unknown report.");
        if (inventoryOnly && kind is not ("inventory" or "low" or "supplier")) return Forbid();
        ViewBag.InventoryOnly = inventoryOnly;
        var settings = await db.SystemSettings.SingleAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(settings.TimezoneMinutes));
        var first = from ?? today.AddDays(-29);
        var last = to ?? today;
        if (first.Year < 2000 || last.Year > 2100 || first > last || last.DayNumber - first.DayNumber > 3660)
            return BadRequest("Provide a valid range of up to ten years.");
        var start = first.ToDateTime(TimeOnly.MinValue).AddMinutes(-settings.TimezoneMinutes);
        var end = last.AddDays(1).ToDateTime(TimeOnly.MinValue).AddMinutes(-settings.TimezoneMinutes);
        var rows = await Load(kind, first, last, start, end, settings.TimezoneMinutes, ct);
        if (!string.IsNullOrWhiteSpace(q)) rows = rows.Where(r => r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        IEnumerable<ReportRow> ordered = sort switch
        {
            "amount" => rows.OrderByDescending(r => r.Amount), "count" => rows.OrderByDescending(r => r.Count),
            _ => rows.OrderBy(r => r.Name)
        };
        rows = ordered.ToList();
        if (export == "xlsx")
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Report");
            sheet.Cell(1, 1).Value = title;
            sheet.Cell(2, 1).Value = $"{first:yyyy-MM-dd} to {last:yyyy-MM-dd}";
            sheet.Cell(4, 1).Value = "Group"; sheet.Cell(4, 2).Value = "Count / units"; sheet.Cell(4, 3).Value = "Amount";
            sheet.Range("A4:C4").Style.Font.Bold = true;
            for (var i = 0; i < rows.Count; i++)
            {
                sheet.Cell(i + 5, 1).Value = rows[i].Name;
                sheet.Cell(i + 5, 2).Value = rows[i].Count;
                sheet.Cell(i + 5, 3).Value = rows[i].Amount;
            }
            sheet.Column(1).Width = 60;
            sheet.Column(2).Width = 20;
            sheet.Column(3).Width = 25;
            sheet.Column(3).Style.NumberFormat.Format = "#,##0.00";
            using var stream = new MemoryStream();
            book.SaveAs(stream);
            return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"cafeflow-{kind}.xlsx");
        }
        if (export == "pdf") return File(ReportPdf.Create(title, first, last, rows), "application/pdf", $"cafeflow-{kind}.pdf");
        var pages = Math.Max(1, (rows.Count + 29) / 30);
        page = Math.Clamp(page, 1, pages);
        return View(new ReportGrid(kind, first, last, q, sort, page, pages, rows.Skip((page - 1) * 30).Take(30).ToList()));
    }

    private async Task<List<ReportRow>> Load(string kind, DateOnly first, DateOnly last, DateTime start, DateTime end, int offset, CancellationToken ct)
    {
        if (kind is "inventory" or "low")
            return await db.Products.Where(p => p.Active && (kind != "low" || p.Stock <= p.MinimumStock))
                .Select(p => new ReportRow(p.Name, p.Stock, p.Stock * p.PurchasePrice)).ToListAsync(ct);
        if (kind == "expense")
            return await db.Expenses.Where(e => e.ExpenseDate >= first && e.ExpenseDate <= last).GroupBy(e => e.ExpenseCategory.Name)
                .Select(g => new ReportRow(g.Key, g.Count(), g.Sum(x => x.Amount))).ToListAsync(ct);
        if (kind == "supplier")
        {
            var invoices = await db.Purchases.Where(p => p.CreatedUtc >= start && p.CreatedUtc < end)
                .Select(p => new { p.Supplier.Name, Total = p.Quantity * p.UnitCost, Paid = db.SupplierPayments.Where(s => s.PurchaseId == p.Id).Sum(s => s.Amount) }).ToListAsync(ct);
            return invoices.GroupBy(x => x.Name).SelectMany(g => new[] { new ReportRow(g.Key + " / purchases", g.Count(), g.Sum(x => x.Total)),
                new ReportRow(g.Key + " / outstanding", g.Count(), g.Sum(x => x.Total - x.Paid)) }).ToList();
        }
        if (kind == "payment")
        {
            var methods = await db.Payments.Where(p => p.CreatedUtc >= start && p.CreatedUtc < end).GroupBy(p => p.Method)
                .Select(g => new { g.Key, Count = g.Count(), Amount = g.Sum(x => x.Reversal ? -x.Amount : x.Amount) }).ToListAsync(ct);
            return methods.Select(x => new ReportRow(x.Key.ToString(), x.Count, x.Amount)).ToList();
        }
        var orders = db.Orders.Where(o => o.IsPaid && (((o.PaidUtc ?? o.CreatedUtc) >= start && (o.PaidUtc ?? o.CreatedUtc) < end) || (o.RefundedUtc >= start && o.RefundedUtc < end)));
        if (kind is "product" or "category")
        {
            var items = await (from o in orders join i in db.OrderItems on o.Id equals i.OrderId
                select new { SaleUtc = o.PaidUtc ?? o.CreatedUtc, o.RefundedUtc, Name = kind == "product" ? i.ProductName : i.CategoryName, i.Quantity, i.UnitPrice }).ToListAsync(ct);
            return items.GroupBy(x => x.Name).Select(g => new ReportRow(g.Key,
                g.Sum(x => Sign(x.SaleUtc, x.RefundedUtc) * x.Quantity), g.Sum(x => Sign(x.SaleUtc, x.RefundedUtc) * x.Quantity * x.UnitPrice))).ToList();
        }
        var headers = await orders.Select(o => new { SaleUtc = o.PaidUtc ?? o.CreatedUtc, o.RefundedUtc, o.Total, o.Tax, o.Cost, o.PreparingUtc, o.Discount, o.Subtotal, o.Service,
            o.CashierName, Customer = o.Customer == null ? "Walk-in" : o.Customer.Name + " #" + o.CustomerId }).ToListAsync(ct);
        if (kind == "profit")
        {
            var entries = headers.Where(h => Inside(h.SaleUtc)).Select(h => new FinancialEntry(h.Total, h.Tax, h.Cost, 1))
                .Concat(headers.Where(h => Inside(h.RefundedUtc)).Select(h => new FinancialEntry(h.Total, h.Tax,
                    h.PreparingUtc == null ? h.Cost : 0, -1))).ToList();
            var expenses = await db.Expenses.Where(e => e.ExpenseDate >= first && e.ExpenseDate <= last).SumAsync(e => e.Amount, ct);
            return [
                new("01 Gross item sales", 0, headers.Where(h => Inside(h.SaleUtc)).Sum(h => h.Subtotal)),
                new("02 Sale discounts", 0, headers.Where(h => Inside(h.SaleUtc)).Sum(h => h.Discount)),
                new("03 Refunds excluding tax", 0, headers.Where(h => Inside(h.RefundedUtc)).Sum(h => h.Total - h.Tax)),
                new("04 Net revenue excluding tax", 0, Finance.Revenue(entries)),
                new("05 Net cost of goods sold", 0, entries.Sum(e => e.Sign * e.Cost)),
                new("06 Recorded expenses", 0, expenses),
                new("07 Net profit", 0, Finance.Profit(entries, expenses))
            ];
        }
        var events = headers.SelectMany(h =>
        {
            var events = new List<(string Key, int Sign, decimal Amount)>();
            if (Inside(h.SaleUtc)) events.Add((Key(h.SaleUtc, h.CashierName, h.Customer), 1, h.Total));
            if (Inside(h.RefundedUtc)) events.Add((Key(h.RefundedUtc!.Value, h.CashierName, h.Customer), -1, -h.Total));
            return events;
        });
        return events.GroupBy(x => x.Key).Select(g => new ReportRow(g.Key, g.Sum(x => x.Sign), g.Sum(x => x.Amount))).ToList();

        bool Inside(DateTime? date) => date >= start && date < end;
        int Sign(DateTime created, DateTime? refunded) => (Inside(created) ? 1 : 0) - (Inside(refunded) ? 1 : 0);
        string Key(DateTime date, string cashier, string customer)
        {
            var local = date.AddMinutes(offset);
            return kind switch
            {
                "weekly" => $"{ISOWeek.GetYear(local)}-W{ISOWeek.GetWeekOfYear(local):00}", "monthly" => local.ToString("yyyy-MM"),
                "annual" => local.ToString("yyyy"), "cashier" => cashier, "customer" => customer, _ => local.ToString("yyyy-MM-dd")
            };
        }
    }
}

internal static class ReportPdf
{
    public static byte[] Create(string title, DateOnly start, DateOnly end, IReadOnlyList<ReportRow> rows)
    {
        // Standard PDF Type 1 fonts are available in readers without platform font dependencies.
        var pages = rows.Chunk(35).ToList();
        if (pages.Count == 0) pages.Add([]);
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{4 + i * 2} 0 R"))}] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"
        };
        for (var i = 0; i < pages.Count; i++)
        {
            var content = new StringBuilder("0.05 0.12 0.26 rg 0 700 595 142 re f\n1 1 1 rg\n");
            Line(content, "CAFEFLOW", 44, 792, 14);
            Line(content, title, 44, 754, 26);
            Line(content, $"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}", 44, 724, 12);
            content.Append("0.05 0.12 0.26 rg\n");
            Line(content, "Group", 44, 670, 11);
            Line(content, "Count / units", 360, 670, 11);
            Line(content, "Amount", 462, 670, 11);
            for (var j = 0; j < pages[i].Length; j++)
            {
                var row = pages[i][j];
                var y = 646 - 16 * j;
                Line(content, row.Name.Length <= 54 ? row.Name : row.Name[..51] + "...", 44, y, 10);
                Line(content, row.Count.ToString("N0", CultureInfo.InvariantCulture), 360, y, 10);
                Line(content, row.Amount.ToString("N2", CultureInfo.InvariantCulture), 462, y, 10);
            }
            Line(content, $"Page {i + 1} of {pages.Count}", 44, 42, 10);
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + i * 2} 0 R >>");
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(content.ToString())} >>\nstream\n{content}endstream");
        }
        using var file = new MemoryStream();
        void Write(string s) => file.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = file.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Root 1 0 R /Size {objects.Count + 1} >>\nstartxref\n{xref}\n%%EOF\n");
        return file.ToArray();
    }

    private static void Line(StringBuilder b, string value, int x, int y, int size)
    {
        var safe = new string(value.Select(ch => ch is >= ' ' and <= '~' ? ch : '?').ToArray())
            .Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        b.Append($"BT /F1 {size} Tf 1 0 0 1 {x} {y} Tm ({safe}) Tj ET\n");
    }
}
