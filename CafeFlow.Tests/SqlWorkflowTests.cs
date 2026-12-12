using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CafeFlow.Tests;

public sealed class LiveSqlFactAttribute : FactAttribute
{
    public LiveSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CAFEFLOW_SQL_TEST")))
            Skip = "Set CAFEFLOW_SQL_TEST to enable the isolated SQL Server workflow test.";
    }
}

public class SqlWorkflowTests
{
    [LiveSqlFact]
    public async Task CheckoutIsAtomicAndIdempotentAndRefundRestoresPendingStock()
    {
        var configured = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CAFEFLOW_SQL_TEST"))
        { InitialCatalog = "CafeFlowTest_" + Guid.NewGuid().ToString("N") };
        var options = new DbContextOptionsBuilder<Store>().UseSqlServer(configured.ConnectionString).Options;
        await using var db = new Store(options);
        const string actor = "staff-integration";
        var ct = CancellationToken.None;
        try
        {
            await db.Database.MigrateAsync(ct);
            var category = new Category { Name = "Integration category" };
            var product = new Product { Category = category, Name = "Integration coffee", Sku = "IT-CF", SellingPrice = 150, PurchasePrice = 40, Stock = 2 };
            db.Add(product);
            await db.SaveChangesAsync(ct);
            var service = new SalesService(db);
            var request = new CheckoutRequest(Guid.NewGuid(), OrderType.Takeaway, null, null, null, false, 0, 0,
                [new(product.Id, 2)], [new(Tender.Cash, 200, null), new(Tender.Card, 100, "integration-terminal")]);
            await Assert.ThrowsAsync<BusinessException>(() => service.Checkout(request with { Payments = [new(Tender.Cash, 250, null)] }, actor, actor, ct));
            await Assert.ThrowsAsync<BusinessException>(() => service.Checkout(request with { Items = [new(product.Id, 3)] }, actor, actor, ct));
            Assert.Equal(2, await db.Products.AsNoTracking().Where(p => p.Id == product.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(0, await db.Orders.CountAsync(ct));

            var id = await service.Checkout(request, actor, actor, ct);
            Assert.Equal(id, await service.Checkout(request, actor, actor, ct));
            Assert.Equal(1, await db.Orders.CountAsync(ct));
            Assert.Equal(2, await db.Payments.CountAsync(ct));
            Assert.Equal(0, await db.Products.AsNoTracking().Where(p => p.Id == product.Id).Select(p => p.Stock).SingleAsync(ct));
            await service.Reverse(id, "Test reversal", true, actor, ct);
            Assert.Equal(2, await db.Payments.CountAsync(p => p.Reversal, ct));
            Assert.Equal(2, await db.Products.AsNoTracking().Where(p => p.Id == product.Id).Select(p => p.Stock).SingleAsync(ct));
            Assert.Equal(new[] { -2, 2 }, await db.InventoryTransactions.OrderBy(x => x.Id).Select(x => x.Quantity).ToArrayAsync(ct));
            Assert.Equal(OrderStatus.Cancelled, await db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync(ct));
            await Assert.ThrowsAsync<BusinessException>(() => service.Reverse(id, "Duplicate", false, actor, ct));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

}
