using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CafeFlow.Tests;

public class QrWorkflowTests
{
    [Fact]
    public void RolesIncludeAllRequiredPortals()
    {
        Assert.Contains(Roles.Admin, Roles.All);
        Assert.Contains(Roles.Waiter, Roles.All);
        Assert.Contains(Roles.Kitchen, Roles.All);
        Assert.Contains(Roles.Cashier, Roles.All);
    }

    [Fact]
    public void IdentityPasswordHasherHashesAndVerifiesSecurely()
    {
        var hasher = new PasswordHasher<IdentityUser>();
        var user = new IdentityUser { UserName = "waiter@cafeflow.local", Email = "waiter@cafeflow.local" };
        var hash = hasher.HashPassword(user, "WaiterPass#2026!");
        Assert.NotEqual("WaiterPass#2026!", hash);
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(user, hash, "WaiterPass#2026!"));
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, hash, "WrongPassword!123"));
    }

    [LiveSqlFact]
    public async Task EndToEndQrToWaiterToKitchenToPosSettlementWorksAtomically()
    {
        var configured = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CAFEFLOW_SQL_TEST"))
        { InitialCatalog = "CafeFlowTest_" + Guid.NewGuid().ToString("N") };
        var options = new DbContextOptionsBuilder<Store>().UseSqlServer(configured.ConnectionString).Options;
        await using var db = new Store(options);
        var ct = CancellationToken.None;
        try
        {
            await db.Database.MigrateAsync(ct);
            var settings = await db.SystemSettings.SingleAsync(ct);
            settings.ServicePercent = 5;
            settings.TaxPercent = 10;

            var cat = new Category { Name = "Specialty Coffee" };
            var latte = new Product { Category = cat, Name = "Latte", Sku = "LAT-1", SellingPrice = 400, PurchasePrice = 120, Stock = 10 };
            var muffin = new Product { Category = cat, Name = "Muffin", Sku = "MUF-1", SellingPrice = 200, PurchasePrice = 60, Stock = 10 };
            var water = new Product { Category = cat, Name = "Water", Sku = "WAT-1", SellingPrice = 100, PurchasePrice = 20, Stock = 10 };
            var table = new CafeTable { Name = "Table 7", Capacity = 4, Status = TableStatus.Available, QrToken = "table7-qr-token" };
            var customer = new Customer { Name = "Amina", Points = 0 };
            db.AddRange(latte, muffin, water, table, customer);
            await db.SaveChangesAsync(ct);

            var service = new SalesService(db);

            // 1. Customer submits QR Round 1
            var qrReq1 = new TableOrderRequest(Guid.NewGuid(), "table7-qr-token", "Amina", "Oat milk", [new(latte.Id, 2), new(muffin.Id, 1)]);
            var order1Id = await service.SubmitTableOrder(qrReq1, ct);
            Assert.Equal(order1Id, await service.SubmitTableOrder(qrReq1, ct)); // idempotent

            // Stock should not be deducted until waiter confirms
            Assert.Equal(10, await db.Products.Where(p => p.Id == latte.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(TableStatus.Occupied, await db.CafeTables.Where(t => t.Id == table.Id).Select(t => t.Status).SingleAsync(ct));

            // 2. Customer submits QR Round 2
            var order2Id = await service.SubmitTableOrder(
                new TableOrderRequest(Guid.NewGuid(), "table7-qr-token", "Amina", null, [new(latte.Id, 1)]), ct);

            // 3. Waiter confirms both rounds to kitchen
            await service.ConfirmTableOrder(order1Id, true, "Oat milk please", "waiter-1", "Waiter One", ct);
            await service.ConfirmTableOrder(order2Id, false, null, "waiter-1", "Waiter One", ct);
            Assert.Equal(7, await db.Products.Where(p => p.Id == latte.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(9, await db.Products.Where(p => p.Id == muffin.Id).Select(p => p.Stock).SingleAsync(ct));

            // 4. Kitchen prepares Round 1 item-by-item
            var r1Items = await db.OrderItems.Where(i => i.OrderId == order1Id).OrderBy(i => i.Id).ToListAsync(ct);
            await service.AdvanceItem(order1Id, r1Items[0].Id, OrderStatus.SentToKitchen, "chef-1", ct);
            Assert.Equal(OrderStatus.Preparing, await db.Orders.Where(o => o.Id == order1Id).Select(o => o.Status).SingleAsync(ct));
            await service.AdvanceItem(order1Id, r1Items[0].Id, OrderStatus.Preparing, "chef-1", ct);
            Assert.Equal(OrderStatus.Preparing, await db.Orders.Where(o => o.Id == order1Id).Select(o => o.Status).SingleAsync(ct));
            await service.AdvanceItem(order1Id, r1Items[1].Id, OrderStatus.SentToKitchen, "chef-1", ct);
            await service.AdvanceItem(order1Id, r1Items[1].Id, OrderStatus.Preparing, "chef-1", ct);
            Assert.Equal(OrderStatus.Ready, await db.Orders.Where(o => o.Id == order1Id).Select(o => o.Status).SingleAsync(ct));

            // Kitchen advances Round 2 at order level
            await service.Advance(order2Id, OrderStatus.SentToKitchen, "chef-1", ct);
            await service.Advance(order2Id, OrderStatus.Preparing, "chef-1", ct);

            // Unpaid order cannot be completed without POS settlement
            await Assert.ThrowsAsync<BusinessException>(() => service.Advance(order1Id, OrderStatus.Ready, "chef-1", ct));

            // 5. Waiter serves both ready orders
            await service.ServeOrder(order1Id, "waiter-1", "Waiter One", ct);
            await service.ServeOrder(order2Id, "waiter-1", "Waiter One", ct);
            Assert.Equal(OrderStatus.Served, await db.Orders.Where(o => o.Id == order1Id).Select(o => o.Status).SingleAsync(ct));
            Assert.Equal(TableStatus.Occupied, await db.CafeTables.Where(t => t.Id == table.Id).Select(t => t.Status).SingleAsync(ct));

            // 6. POS settles both rounds + 1 extra Water add-on (400*2 + 200*1 + 400*1 + 100*1 = 1500 subtotal)
            var expectedTotals = Pricing.Calculate(1500m, 0m, 0m, 5m, 10m); // 1500 + 75 + 157.50 = 1732.50
            var settleReq = new SettleTableRequest(
                Guid.NewGuid(),
                table.Id,
                [order1Id, order2Id],
                customer.Id,
                "Window booth",
                false,
                0m,
                0,
                [new(water.Id, 1)],
                [new(Tender.Cash, 1000m, null), new(Tender.Card, expectedTotals.Total - 1000m, "POS-8821")]);

            var primaryId = await service.SettleTable(settleReq, "cashier-1", "Cashier One", ct);
            Assert.Equal(order1Id, primaryId);
            Assert.Equal(primaryId, await service.SettleTable(settleReq, "cashier-1", "Cashier One", ct)); // idempotent

            var settledOrders = await db.Orders.Include(o => o.Payments).Where(o => o.SettlementGroupId == settleReq.RequestId).ToListAsync(ct);
            Assert.Equal(2, settledOrders.Count);
            Assert.All(settledOrders, o =>
            {
                Assert.True(o.IsPaid);
                Assert.Equal(OrderStatus.Completed, o.Status);
                Assert.Equal(o.Total, o.Payments.Sum(p => p.Amount));
            });
            Assert.Equal(expectedTotals.Total, settledOrders.Sum(o => o.Total));
            Assert.Equal(9, await db.Products.Where(p => p.Id == water.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(7, await db.Products.Where(p => p.Id == latte.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(TableStatus.Available, await db.CafeTables.Where(t => t.Id == table.Id).Select(t => t.Status).SingleAsync(ct));
            Assert.Equal(15, await db.Customers.Where(c => c.Id == customer.Id).Select(c => c.Points).SingleAsync(ct));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    [LiveSqlFact]
    public async Task CancellingPendingWaiterAndSentToKitchenHandlesStockAndTableReleaseCorrectly()
    {
        var configured = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CAFEFLOW_SQL_TEST"))
        { InitialCatalog = "CafeFlowTest_" + Guid.NewGuid().ToString("N") };
        var options = new DbContextOptionsBuilder<Store>().UseSqlServer(configured.ConnectionString).Options;
        await using var db = new Store(options);
        var ct = CancellationToken.None;
        try
        {
            await db.Database.MigrateAsync(ct);
            var cat = new Category { Name = "Tea" };
            var tea = new Product { Category = cat, Name = "Matcha", Sku = "TEA-1", SellingPrice = 300, PurchasePrice = 90, Stock = 5 };
            var table = new CafeTable { Name = "Table 9", Capacity = 2, Status = TableStatus.Available, QrToken = "table9-qr-token" };
            db.AddRange(tea, table);
            await db.SaveChangesAsync(ct);

            var service = new SalesService(db);
            var o1 = await service.SubmitTableOrder(new TableOrderRequest(Guid.NewGuid(), "table9-qr-token", null, null, [new(tea.Id, 2)]), ct);
            await service.Reverse(o1, "Customer changed mind", true, "waiter-1", ct);
            Assert.Equal(5, await db.Products.Where(p => p.Id == tea.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(TableStatus.Available, await db.CafeTables.Where(t => t.Id == table.Id).Select(t => t.Status).SingleAsync(ct));

            var o2 = await service.SubmitTableOrder(new TableOrderRequest(Guid.NewGuid(), "table9-qr-token", null, null, [new(tea.Id, 2)]), ct);
            await service.ConfirmTableOrder(o2, false, null, "waiter-1", "Waiter One", ct);
            Assert.Equal(3, await db.Products.Where(p => p.Id == tea.Id).Select(p => p.Stock).SingleAsync(ct));
            await service.Reverse(o2, "Out of oat milk", true, "waiter-1", ct);
            Assert.Equal(5, await db.Products.Where(p => p.Id == tea.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(TableStatus.Available, await db.CafeTables.Where(t => t.Id == table.Id).Select(t => t.Status).SingleAsync(ct));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
