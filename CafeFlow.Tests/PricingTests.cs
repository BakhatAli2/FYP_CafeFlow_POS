using CafeFlow.Application;
using CafeFlow.Domain;
using Xunit;

namespace CafeFlow.Tests;

public class PricingTests
{
    [Fact]
    public void CheckoutAppliesDiscountThenServiceThenTax()
    {
        var result = Pricing.Calculate(1000, 10, 50, 5, 15);
        Assert.Equal(new Totals(1000m, 150m, 42.50m, 133.88m, 1026.38m), result);
    }

    [Fact]
    public void FullDiscountIsRejected() =>
        Assert.Throws<BusinessException>(() => Pricing.Calculate(100, 100, 0, 0, 0));

    [Fact]
    public void SplitTenderAcceptsExactTotal()
    {
        Pricing.ValidatePayments([new(Tender.Cash, 400, null), new(Tender.Card, 600, "T1")], 1000);
    }

    [Theory]
    [InlineData(999.99, "POS-1")]
    [InlineData(1000.00, null)]
    [InlineData(1000.001, "POS-1")]
    public void InvalidAmountOrMissingReferenceRejectsPayment(double amount, string? reference) =>
        Assert.Throws<BusinessException>(() => Pricing.ValidatePayments([new(Tender.Card, (decimal)amount, reference)], 1000));

    [Fact]
    public void ProfitExcludesTaxAndSubtractsExpensesAndNetCost()
    {
        FinancialEntry[] events = [new(1150, 150, 410, 1), new(230, 30, 75, -1)];
        Assert.Equal(800, Finance.Revenue(events));
        Assert.Equal(365, Finance.Profit(events, 100));
    }
}
