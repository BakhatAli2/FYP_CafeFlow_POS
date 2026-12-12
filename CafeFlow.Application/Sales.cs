using CafeFlow.Domain;

namespace CafeFlow.Application;

public sealed class BusinessException(string message) : Exception(message);
public sealed record CartLine(int ProductId, int Quantity);
public sealed record TenderLine(Tender Method, decimal Amount, string? Reference);
public sealed record CheckoutRequest(Guid RequestId, OrderType Type, int? CustomerId, int? TableId,
    string? Notes, bool Priority, decimal DiscountPercent, int RedeemPoints, CartLine[] Items, TenderLine[] Payments);
public sealed record TableOrderRequest(Guid RequestId, string QrToken, string? GuestName, string? Notes, CartLine[] Items);
public sealed record SettleTableRequest(Guid RequestId, int TableId, int[] OrderIds, int? CustomerId,
    string? Notes, bool Priority, decimal DiscountPercent, int RedeemPoints, CartLine[] ExtraItems, TenderLine[] Payments);
public sealed record Totals(decimal Subtotal, decimal Discount, decimal Service, decimal Tax, decimal Total);
public interface ISales
{
    Task<int> Checkout(CheckoutRequest request, string actor, string display, CancellationToken ct);
    Task<int> SubmitTableOrder(TableOrderRequest request, CancellationToken ct);
    Task ConfirmTableOrder(int orderId, bool priority, string? notes, string actor, string display, CancellationToken ct);
    Task AdvanceItem(int orderId, int itemId, OrderStatus expected, string actor, CancellationToken ct);
    Task ServeOrder(int orderId, string actor, string display, CancellationToken ct);
    Task<int> SettleTable(SettleTableRequest request, string actor, string display, CancellationToken ct);
    Task Reverse(int id, string reason, bool cancel, string actor, CancellationToken ct);
    Task Advance(int id, OrderStatus expected, string actor, CancellationToken ct);
}
public static class Pricing
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static Totals Calculate(decimal subtotal, decimal discountPercent, decimal redemption, decimal servicePercent, decimal taxPercent)
    {
        var discount = Round(subtotal * discountPercent / 100) + redemption;
        if (subtotal <= 0 || discount < 0 || discount >= subtotal)
            throw new BusinessException("The discount must leave a positive amount payable.");
        var net = subtotal - discount;
        var service = Round(net * servicePercent / 100);
        var tax = Round((net + service) * taxPercent / 100);
        return new(subtotal, discount, service, tax, net + service + tax);
    }
    public static void ValidatePayments(TenderLine[] payments, decimal total)
    {
        if (payments.Length is < 1 or > 5 || payments.Any(p => p is null || !Enum.IsDefined(p.Method) ||
            p.Amount <= 0 || Round(p.Amount) != p.Amount || p.Amount > total ||
            p.Reference?.Length > 120 || (p.Method != Tender.Cash && string.IsNullOrWhiteSpace(p.Reference))) ||
            payments.Sum(p => p.Amount) != total)
            throw new BusinessException("Enter valid payment amounts that add up to the total. Non-cash payments require a transaction reference.");
    }
}
public sealed record FinancialEntry(decimal Total, decimal Tax, decimal Cost, int Sign);
public static class Finance
{
    public static decimal Revenue(IEnumerable<FinancialEntry> entries) => entries.Sum(e => e.Sign * (e.Total - e.Tax));
    public static decimal Profit(IEnumerable<FinancialEntry> entries, decimal expenses) =>
        entries.Sum(e => e.Sign * (e.Total - e.Tax - e.Cost)) - expenses;
}
