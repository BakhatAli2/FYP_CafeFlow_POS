using System.Data;
using CafeFlow.Application;
using CafeFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Infrastructure;

public sealed class SalesService(Store db) : ISales
{
    public async Task<int> Checkout(CheckoutRequest r, string actor, string display, CancellationToken ct)
    {
        if (r.RequestId == Guid.Empty || !Enum.IsDefined(r.Type) || r.Items is null ||
            r.Items.Length is < 1 or > 100 || r.Items.Any(i => i is null || i.Quantity is < 1 or > 100 || i.ProductId < 1) ||
            r.Items.Select(i => i.ProductId).Distinct().Count() != r.Items.Length || r.Payments is null ||
            r.Notes?.Length > 500 || r.DiscountPercent < 0 || r.RedeemPoints < 0 ||
            (r.Type != OrderType.DineIn && r.TableId.HasValue))
            throw new BusinessException("Check the order type, cart, notes and discounts.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previous = await db.Orders.SingleOrDefaultAsync(o => o.RequestId == r.RequestId, ct);
        if (previous is not null)
        {
            if (previous.CashierId != actor) throw new BusinessException("This request identifier is already in use.");
            return previous.Id;
        }

        var settings = await db.SystemSettings.SingleAsync(ct);
        if (r.DiscountPercent > settings.MaxDiscountPercent)
            throw new BusinessException($"Maximum discount is {settings.MaxDiscountPercent:0.##}%.");
        var customer = r.CustomerId.HasValue ? await db.Customers.FindAsync([r.CustomerId.Value], ct) : null;
        if (r.CustomerId.HasValue && customer is null) throw new BusinessException("Customer is unavailable.");
        if (r.RedeemPoints > Math.Max(0, customer?.Points ?? 0) || (r.RedeemPoints > 0 && settings.PointValue <= 0))
            throw new BusinessException("Insufficient redeemable points.");

        var table = r.TableId.HasValue ? await db.CafeTables.FindAsync([r.TableId.Value], ct) : null;
        if (r.TableId.HasValue && (table is null || table.Status != TableStatus.Available))
            throw new BusinessException("This table is unavailable.");
        if (table is not null && await db.Reservations.AnyAsync(x => x.CafeTableId == table.Id &&
                (x.Status == ReservationStatus.Booked || x.Status == ReservationStatus.Seated) && x.StartsUtc >= DateTime.UtcNow.AddHours(-2) &&
                x.StartsUtc < DateTime.UtcNow.AddHours(2), ct))
            throw new BusinessException("This table has a reservation within the current service window.");

        var ids = r.Items.Select(i => i.ProductId).ToArray();
        var products = await db.Products.Include(p => p.Category).Where(p => ids.Contains(p.Id) && p.Active).ToDictionaryAsync(p => p.Id, ct);
        var now = DateTime.UtcNow;
        var order = new Order
        {
            RequestId = r.RequestId, Number = $"CF-{r.RequestId:N}", CreatedUtc = now, PaidUtc = now,
            Type = r.Type, Source = OrderSource.Pos, Status = OrderStatus.Pending, IsPaid = true,
            Customer = customer, CafeTable = table, CashierId = actor, CashierName = display,
            Notes = r.Notes?.Trim(), Priority = r.Priority, Currency = settings.Currency
        };

        foreach (var line in r.Items.OrderBy(i => i.ProductId))
        {
            if (!products.TryGetValue(line.ProductId, out var product) || product.Stock < line.Quantity)
                throw new BusinessException($"Insufficient stock for {product?.Name ?? $"product #{line.ProductId}"}.");
            order.Items.Add(new OrderItem
            {
                Product = product, ProductName = product.Name, CategoryName = product.Category.Name,
                Quantity = line.Quantity, UnitPrice = product.SellingPrice, UnitCost = product.PurchasePrice,
                Status = OrderStatus.Pending
            });
        }
        var totals = Pricing.Calculate(order.Items.Sum(i => i.Quantity * i.UnitPrice), r.DiscountPercent,
            r.RedeemPoints * settings.PointValue, settings.ServicePercent, settings.TaxPercent);
        Pricing.ValidatePayments(r.Payments, totals.Total);
        (order.Subtotal, order.Discount, order.Service, order.Tax, order.Total) =
            (totals.Subtotal, totals.Discount, totals.Service, totals.Tax, totals.Total);
        order.Cost = order.Items.Sum(i => i.Quantity * i.UnitCost);
        db.Add(order);
        foreach (var item in order.Items)
        {
            item.Product.Stock -= item.Quantity;
            db.Add(new InventoryMovement { Product = item.Product, Quantity = -item.Quantity,
                Balance = item.Product.Stock, Order = order, Kind = MovementKind.Sale, Actor = actor, Reason = "Paid checkout", CreatedUtc = now });
        }
        foreach (var p in r.Payments)
            order.Payments.Add(new Payment { Method = p.Method, Amount = p.Amount, Reference = p.Reference?.Trim(), CreatedUtc = now });
        if (table is not null) table.Status = TableStatus.Occupied;
        if (customer is not null)
        {
            order.RedeemedPoints = r.RedeemPoints;
            order.EarnedPoints = settings.SpendPerPoint > 0
                ? (int)Math.Min(int.MaxValue - (long)customer.Points + r.RedeemPoints, decimal.Floor((order.Subtotal - order.Discount) / settings.SpendPerPoint)) : 0;
            Loyalty(customer, order, -order.RedeemedPoints, "Redemption");
            Loyalty(customer, order, order.EarnedPoints, "Checkout");
        }
        db.Add(new Audit { Actor = actor, Action = $"Checkout {order.Number}" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return order.Id;
    }

    public async Task<int> SubmitTableOrder(TableOrderRequest r, CancellationToken ct)
    {
        if (r.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(r.QrToken) || r.Items is null ||
            r.Items.Length is < 1 or > 100 || r.Items.Any(i => i is null || i.Quantity is < 1 or > 100 || i.ProductId < 1) ||
            r.Items.Select(i => i.ProductId).Distinct().Count() != r.Items.Length ||
            r.GuestName?.Length > 120 || r.Notes?.Length > 500)
            throw new BusinessException("Check your selected items, name, and notes.");

        var token = r.QrToken.Trim();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previous = await db.Orders.SingleOrDefaultAsync(o => o.RequestId == r.RequestId, ct);
        if (previous is not null)
        {
            if (previous.Source != OrderSource.QrTable) throw new BusinessException("This request identifier is already in use.");
            return previous.Id;
        }

        var table = await db.CafeTables.SingleOrDefaultAsync(t => t.QrToken == token, ct)
            ?? throw new BusinessException("This table QR code is invalid or no longer active.");
        var settings = await db.SystemSettings.SingleAsync(ct);
        var ids = r.Items.Select(i => i.ProductId).ToArray();
        var products = await db.Products.Include(p => p.Category).Where(p => ids.Contains(p.Id) && p.Active).ToDictionaryAsync(p => p.Id, ct);
        var now = DateTime.UtcNow;

        var order = new Order
        {
            RequestId = r.RequestId,
            Number = $"QR-{r.RequestId:N}",
            CreatedUtc = now,
            Type = OrderType.DineIn,
            Source = OrderSource.QrTable,
            Status = OrderStatus.PendingWaiter,
            IsPaid = false,
            CafeTable = table,
            CashierId = "qr-table",
            CashierName = "QR Table Order",
            GuestName = string.IsNullOrWhiteSpace(r.GuestName) ? null : r.GuestName.Trim(),
            Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim(),
            Currency = settings.Currency
        };

        foreach (var line in r.Items.OrderBy(i => i.ProductId))
        {
            if (!products.TryGetValue(line.ProductId, out var product) || product.Stock < line.Quantity)
                throw new BusinessException($"Insufficient stock for {product?.Name ?? $"product #{line.ProductId}"}.");
            order.Items.Add(new OrderItem
            {
                Product = product,
                ProductName = product.Name,
                CategoryName = product.Category.Name,
                Quantity = line.Quantity,
                UnitPrice = product.SellingPrice,
                UnitCost = product.PurchasePrice,
                Status = OrderStatus.PendingWaiter
            });
        }

        var totals = Pricing.Calculate(order.Items.Sum(i => i.Quantity * i.UnitPrice), 0, 0, settings.ServicePercent, settings.TaxPercent);
        (order.Subtotal, order.Discount, order.Service, order.Tax, order.Total) =
            (totals.Subtotal, totals.Discount, totals.Service, totals.Tax, totals.Total);
        order.Cost = order.Items.Sum(i => i.Quantity * i.UnitCost);
        if (table.Status == TableStatus.Available) table.Status = TableStatus.Occupied;

        db.Add(order);
        db.Add(new Audit { Actor = "qr-table", Action = $"QR order {order.Number} placed at {table.Name}" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return order.Id;
    }

    public async Task ConfirmTableOrder(int orderId, bool priority, string? notes, string actor, string display, CancellationToken ct)
    {
        if (notes?.Length > 500) throw new BusinessException("Order notes cannot exceed 500 characters.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await GetOrder(orderId, ct);
        if (order.Status != OrderStatus.PendingWaiter)
            throw new BusinessException("Only orders waiting for waiter confirmation can be dispatched to the kitchen.");

        var now = DateTime.UtcNow;
        foreach (var item in order.Items)
        {
            if (!item.Product.Active || item.Product.Stock < item.Quantity)
                throw new BusinessException($"Insufficient stock for {item.ProductName}.");
            item.Product.Stock -= item.Quantity;
            item.Status = OrderStatus.SentToKitchen;
            db.Add(new InventoryMovement
            {
                Product = item.Product,
                Quantity = -item.Quantity,
                Balance = item.Product.Stock,
                Order = order,
                Kind = MovementKind.Sale,
                Actor = actor,
                Reason = "Table order confirmed by waiter",
                CreatedUtc = now
            });
        }

        order.Status = OrderStatus.SentToKitchen;
        order.WaiterConfirmedUtc = now;
        order.SentToKitchenUtc = now;
        order.WaiterId = actor;
        order.WaiterName = display;
        order.Priority = priority;
        if (notes is not null) order.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (order.CafeTable is not null && order.CafeTable.Status == TableStatus.Available)
            order.CafeTable.Status = TableStatus.Occupied;

        db.Add(new Audit { Actor = actor, Action = $"Waiter confirmed {order.Number} to kitchen" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task Advance(int id, OrderStatus expected, string actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await GetOrder(id, ct);
        if (order.Status != expected) throw new BusinessException("The order status changed. Refresh and try again.");
        var now = DateTime.UtcNow;
        switch (order.Status)
        {
            case OrderStatus.Pending:
            case OrderStatus.SentToKitchen:
                order.PreparingUtc ??= now;
                order.Status = OrderStatus.Preparing;
                foreach (var item in order.Items.Where(i => i.Status is OrderStatus.Pending or OrderStatus.SentToKitchen))
                {
                    item.Status = OrderStatus.Preparing;
                    item.PreparingUtc ??= now;
                }
                break;
            case OrderStatus.Preparing:
                order.PreparingUtc ??= now;
                order.ReadyUtc = now;
                order.Status = OrderStatus.Ready;
                foreach (var item in order.Items.Where(i => i.Status is OrderStatus.Pending or OrderStatus.SentToKitchen or OrderStatus.Preparing))
                {
                    item.Status = OrderStatus.Ready;
                    item.PreparingUtc ??= now;
                    item.ReadyUtc ??= now;
                }
                break;
            case OrderStatus.Ready:
            case OrderStatus.Served:
                if (!order.IsPaid)
                    throw new BusinessException("Collect payment at POS before completing an unpaid table order.");
                order.ClosedUtc = now;
                order.Status = OrderStatus.Completed;
                foreach (var item in order.Items.Where(i => i.Status != OrderStatus.Completed))
                {
                    item.ServedUtc ??= now;
                    item.Status = OrderStatus.Completed;
                }
                await ReleaseTableIfClear(order.CafeTable, order.Id, ct);
                break;
            default: throw new BusinessException("The order is already closed.");
        }
        db.Add(new Audit { Actor = actor, Action = $"Order {order.Number} advanced to {order.Status}" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AdvanceItem(int orderId, int itemId, OrderStatus expected, string actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await GetOrder(orderId, ct);
        var item = order.Items.SingleOrDefault(i => i.Id == itemId) ?? throw new BusinessException("Order item was not found.");
        if (item.Status != expected) throw new BusinessException("The item status changed. Refresh and try again.");
        var now = DateTime.UtcNow;

        switch (item.Status)
        {
            case OrderStatus.Pending:
            case OrderStatus.SentToKitchen:
                item.Status = OrderStatus.Preparing;
                item.PreparingUtc ??= now;
                break;
            case OrderStatus.Preparing:
                item.Status = OrderStatus.Ready;
                item.PreparingUtc ??= now;
                item.ReadyUtc = now;
                break;
            default:
                throw new BusinessException("This item cannot be advanced from its current status.");
        }

        if (order.Items.All(i => i.Status is OrderStatus.Ready or OrderStatus.Served or OrderStatus.Completed))
        {
            order.PreparingUtc ??= now;
            order.ReadyUtc ??= now;
            if (order.Status is OrderStatus.Pending or OrderStatus.SentToKitchen or OrderStatus.Preparing)
                order.Status = OrderStatus.Ready;
        }
        else if (order.Items.Any(i => i.Status is OrderStatus.Preparing or OrderStatus.Ready))
        {
            order.PreparingUtc ??= now;
            if (order.Status is OrderStatus.Pending or OrderStatus.SentToKitchen)
                order.Status = OrderStatus.Preparing;
        }

        db.Add(new Audit { Actor = actor, Action = $"Order {order.Number} item {item.ProductName} -> {item.Status}" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ServeOrder(int orderId, string actor, string display, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await GetOrder(orderId, ct);
        if (order.Status != OrderStatus.Ready)
            throw new BusinessException("Only ready orders can be marked as served.");

        var now = DateTime.UtcNow;
        order.ServedUtc = now;
        order.WaiterId ??= actor;
        order.WaiterName ??= display;

        foreach (var item in order.Items)
        {
            item.ServedUtc ??= now;
            item.Status = order.IsPaid ? OrderStatus.Completed : OrderStatus.Served;
        }

        if (order.IsPaid)
        {
            order.Status = OrderStatus.Completed;
            order.ClosedUtc = now;
            await ReleaseTableIfClear(order.CafeTable, order.Id, ct);
        }
        else
        {
            order.Status = OrderStatus.Served;
        }

        db.Add(new Audit { Actor = actor, Action = $"Waiter served {order.Number}" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> SettleTable(SettleTableRequest r, string actor, string display, CancellationToken ct)
    {
        if (r.RequestId == Guid.Empty || r.TableId < 1 || r.OrderIds is null || r.OrderIds.Length < 1 ||
            r.ExtraItems is null || r.ExtraItems.Length > 100 ||
            r.ExtraItems.Any(i => i is null || i.Quantity is < 1 or > 100 || i.ProductId < 1) ||
            r.ExtraItems.Select(i => i.ProductId).Distinct().Count() != r.ExtraItems.Length ||
            r.Payments is null || r.Notes?.Length > 500 || r.DiscountPercent < 0 || r.RedeemPoints < 0)
            throw new BusinessException("Check the table settlement items, notes, and discounts.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previous = await db.Orders.Where(o => o.SettlementGroupId == r.RequestId || o.RequestId == r.RequestId)
            .OrderBy(o => o.Id).FirstOrDefaultAsync(ct);
        if (previous is not null)
        {
            if (previous.CashierId != actor) throw new BusinessException("This request identifier is already in use.");
            return previous.Id;
        }

        var settings = await db.SystemSettings.SingleAsync(ct);
        if (r.DiscountPercent > settings.MaxDiscountPercent)
            throw new BusinessException($"Maximum discount is {settings.MaxDiscountPercent:0.##}%.");
        var customer = r.CustomerId.HasValue ? await db.Customers.FindAsync([r.CustomerId.Value], ct) : null;
        if (r.CustomerId.HasValue && customer is null) throw new BusinessException("Customer is unavailable.");
        if (r.RedeemPoints > Math.Max(0, customer?.Points ?? 0) || (r.RedeemPoints > 0 && settings.PointValue <= 0))
            throw new BusinessException("Insufficient redeemable points.");

        var table = await db.CafeTables.FindAsync([r.TableId], ct)
            ?? throw new BusinessException("Table was not found.");

        var orderIds = r.OrderIds.Distinct().ToArray();
        var orders = await db.Orders.Include(o => o.Items).ThenInclude(i => i.Product).Include(o => o.Payments)
            .AsSplitQuery()
            .Where(o => orderIds.Contains(o.Id) && o.CafeTableId == table.Id && !o.IsPaid &&
                        o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded)
            .OrderBy(o => o.Id).ToListAsync(ct);
        if (orders.Count != orderIds.Length)
            throw new BusinessException("One or more table orders changed or were already settled. Refresh and try again.");

        var now = DateTime.UtcNow;
        foreach (var order in orders.Where(o => o.Status == OrderStatus.PendingWaiter))
        {
            foreach (var item in order.Items)
            {
                if (!item.Product.Active || item.Product.Stock < item.Quantity)
                    throw new BusinessException($"Insufficient stock for {item.ProductName}.");
                item.Product.Stock -= item.Quantity;
                item.Status = OrderStatus.Pending;
                db.Add(new InventoryMovement
                {
                    Product = item.Product,
                    Quantity = -item.Quantity,
                    Balance = item.Product.Stock,
                    Order = order,
                    Kind = MovementKind.Sale,
                    Actor = actor,
                    Reason = "Table order settled at POS",
                    CreatedUtc = now
                });
            }
            order.Status = OrderStatus.Pending;
            order.WaiterConfirmedUtc ??= now;
            order.SentToKitchenUtc ??= now;
        }

        var primary = orders[0];
        if (r.ExtraItems.Length > 0)
        {
            var extraIds = r.ExtraItems.Select(i => i.ProductId).ToArray();
            var extraProducts = await db.Products.Include(p => p.Category)
                .Where(p => extraIds.Contains(p.Id) && p.Active).ToDictionaryAsync(p => p.Id, ct);
            foreach (var line in r.ExtraItems.OrderBy(i => i.ProductId))
            {
                if (!extraProducts.TryGetValue(line.ProductId, out var product) || product.Stock < line.Quantity)
                    throw new BusinessException($"Insufficient stock for {product?.Name ?? $"product #{line.ProductId}"}.");
                product.Stock -= line.Quantity;
                var newItem = new OrderItem
                {
                    Product = product,
                    ProductName = product.Name,
                    CategoryName = product.Category.Name,
                    Quantity = line.Quantity,
                    UnitPrice = product.SellingPrice,
                    UnitCost = product.PurchasePrice,
                    Status = primary.Status == OrderStatus.Served ? OrderStatus.Completed : OrderStatus.Pending
                };
                primary.Items.Add(newItem);
                primary.Cost += line.Quantity * product.PurchasePrice;
                db.Add(new InventoryMovement
                {
                    Product = product,
                    Quantity = -line.Quantity,
                    Balance = product.Stock,
                    Order = primary,
                    Kind = MovementKind.Sale,
                    Actor = actor,
                    Reason = "POS add-on during table settlement",
                    CreatedUtc = now
                });
            }
        }

        var orderSubtotals = orders.Select(o => o.Items.Sum(i => i.Quantity * i.UnitPrice)).ToArray();
        var grandSubtotal = orderSubtotals.Sum();
        var totals = Pricing.Calculate(grandSubtotal, r.DiscountPercent, r.RedeemPoints * settings.PointValue,
            settings.ServicePercent, settings.TaxPercent);
        Pricing.ValidatePayments(r.Payments, totals.Total);

        var allocatedDiscount = 0m;
        var allocatedService = 0m;
        var allocatedTax = 0m;
        for (var idx = 0; idx < orders.Count; idx++)
        {
            var o = orders[idx];
            var sub = orderSubtotals[idx];
            decimal disc, svc, tax;
            if (idx == orders.Count - 1)
            {
                disc = totals.Discount - allocatedDiscount;
                svc = totals.Service - allocatedService;
                tax = totals.Tax - allocatedTax;
            }
            else
            {
                var ratio = sub / grandSubtotal;
                disc = Pricing.Round(totals.Discount * ratio);
                svc = Pricing.Round(totals.Service * ratio);
                tax = Pricing.Round(totals.Tax * ratio);
                allocatedDiscount += disc;
                allocatedService += svc;
                allocatedTax += tax;
            }
            o.Subtotal = sub;
            o.Discount = disc;
            o.Service = svc;
            o.Tax = tax;
            o.Total = sub - disc + svc + tax;
        }

        // Allocate tender lines across orders so every order's Payments sum equals its Total.
        var paymentCursor = 0;
        var paymentRemaining = r.Payments[0].Amount;
        foreach (var o in orders)
        {
            var needed = o.Total;
            while (needed > 0)
            {
                if (paymentRemaining <= 0)
                {
                    paymentCursor++;
                    paymentRemaining = r.Payments[paymentCursor].Amount;
                }
                var take = Math.Min(needed, paymentRemaining);
                var p = r.Payments[paymentCursor];
                o.Payments.Add(new Payment
                {
                    Method = p.Method,
                    Amount = take,
                    Reference = p.Reference?.Trim(),
                    CreatedUtc = now
                });
                needed -= take;
                paymentRemaining -= take;
            }

            o.IsPaid = true;
            o.PaidUtc = now;
            o.CashierId = actor;
            o.CashierName = display;
            o.Customer = customer;
            o.SettlementGroupId = r.RequestId;
            if (r.Priority) o.Priority = true;
            if (!string.IsNullOrWhiteSpace(r.Notes))
            {
                var combined = string.IsNullOrWhiteSpace(o.Notes) ? r.Notes.Trim() : $"{o.Notes} | POS: {r.Notes.Trim()}";
                o.Notes = combined.Length <= 500 ? combined : combined[..500];
            }
            if (o.Status == OrderStatus.Served)
            {
                o.Status = OrderStatus.Completed;
                o.ClosedUtc = now;
                foreach (var item in o.Items) item.Status = OrderStatus.Completed;
            }
        }

        if (customer is not null)
        {
            primary.RedeemedPoints = r.RedeemPoints;
            primary.EarnedPoints = settings.SpendPerPoint > 0
                ? (int)Math.Min(int.MaxValue - (long)customer.Points + r.RedeemPoints, decimal.Floor((totals.Subtotal - totals.Discount) / settings.SpendPerPoint))
                : 0;
            Loyalty(customer, primary, -primary.RedeemedPoints, "Redemption");
            Loyalty(customer, primary, primary.EarnedPoints, "Checkout");
        }

        var settledIds = orders.Select(o => o.Id).ToArray();
        var anyOpenOnTable = await db.Orders.AnyAsync(o =>
            o.CafeTableId == table.Id && !settledIds.Contains(o.Id) &&
            o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded, ct);
        if (!anyOpenOnTable && orders.All(o => o.Status == OrderStatus.Completed))
            table.Status = TableStatus.Available;

        db.Add(new Audit { Actor = actor, Action = $"Settled table {table.Name} ({orders.Count} order(s), {totals.Total:N2} {settings.Currency})" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return primary.Id;
    }

    public async Task Reverse(int id, string reason, bool cancel, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            throw new BusinessException("Enter a refund reason of up to 500 characters.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await GetOrder(id, ct);
        if (order.RefundedUtc.HasValue || (cancel && order.Status is not (OrderStatus.Pending or OrderStatus.PendingWaiter or OrderStatus.SentToKitchen)))
            throw new BusinessException("The order is already reversed or no longer eligible for cancellation.");
        var now = DateTime.UtcNow;
        var releaseTable = order.Status != OrderStatus.Completed;
        // Unprepared orders (Pending or SentToKitchen) return deducted stock. PendingWaiter had not deducted stock yet.
        if (order.Status is OrderStatus.Pending or OrderStatus.SentToKitchen)
        {
            foreach (var item in order.Items)
            {
                item.Product.Stock = checked(item.Product.Stock + item.Quantity);
                db.Add(new InventoryMovement { Product = item.Product, Quantity = item.Quantity, Balance = item.Product.Stock,
                    Order = order, Kind = MovementKind.Refund, Reason = "Unprepared goods returned", Actor = actor, CreatedUtc = now });
            }
        }
        foreach (var p in order.Payments.ToArray())
            order.Payments.Add(new Payment { Method = p.Method, Amount = p.Amount, Reference = p.Reference,
                CreatedUtc = now, Reversal = true });
        if (order.Customer is not null)
        {
            var points = (long)order.Customer.Points + order.RedeemedPoints - order.EarnedPoints;
            if (points is > int.MaxValue or < int.MinValue) throw new BusinessException("The loyalty balance would exceed its supported range.");
            Loyalty(order.Customer, order, order.RedeemedPoints - order.EarnedPoints, "Refund");
        }
        order.RefundedUtc = now;
        order.RefundReason = reason.Trim();
        order.Status = cancel ? OrderStatus.Cancelled : OrderStatus.Refunded;
        foreach (var item in order.Items) item.Status = order.Status;
        if (releaseTable) await ReleaseTableIfClear(order.CafeTable, order.Id, ct);
        db.Add(new Audit { Actor = actor, Action = $"Order {order.Number} reversed" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task ReleaseTableIfClear(CafeTable? table, int excludingOrderId, CancellationToken ct)
    {
        if (table is null) return;
        var stillActive = await db.Orders.AnyAsync(o =>
            o.CafeTableId == table.Id && o.Id != excludingOrderId &&
            o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded, ct);
        if (!stillActive) table.Status = TableStatus.Available;
    }

    private async Task<Order> GetOrder(int id, CancellationToken ct) =>
        await db.Orders.Include(o => o.Items).ThenInclude(i => i.Product).Include(o => o.Payments)
            .Include(o => o.Customer).Include(o => o.CafeTable).AsSplitQuery().SingleOrDefaultAsync(o => o.Id == id, ct)
        ?? throw new BusinessException("Order was not found.");

    private void Loyalty(Customer customer, Order order, int points, string reason)
    {
        if (points == 0) return;
        customer.Points = checked(customer.Points + points);
        db.Add(new LoyaltyMovement { Customer = customer, Order = order, Points = points, Reason = reason });
    }
}
