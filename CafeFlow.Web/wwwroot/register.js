"use strict";
const byId = id => document.getElementById(id);
const data = JSON.parse(byId("register-data").textContent);
const stock = new Map(data.products.map(product => [product.id, product]));
const customers = new Map(data.customers.map(customer => [customer.id, customer]));
const cart = new Map();
const settings = data.settings;
const checkout = byId("checkout");
const dialog = byId("payment-dialog");
const payments = byId("payments");
const currency = Number.prototype.toLocaleString;
let openBills = data.openBills ?? [];
let activeTableBill = null;
let category = "";
let pending = false;
let requestId = null;
let paymentRows = [];
const cents = amount => Math.round((Number(amount) + Number.EPSILON) * 100);
const money = amount => settings.currency + " " + currency.call(amount / 100, undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const num = id => Number(byId(id).value);
const button = (text, label, handler) => {
    const element = document.createElement("button");
    element.type = "button";
    element.className = "btn btn-sm btn-light";
    element.textContent = text;
    element.setAttribute("aria-label", label);
    element.addEventListener("click", handler);
    return element;
};
customers.forEach(customer => byId("customer").add(new Option(customer.name + " · " + customer.points + " pts", customer.id)));
enhanceSelect(byId("customer"));
byId("customer").addEventListener("change", () => {
    byId("redeem").max = Math.max(0, customers.get(num("customer"))?.points ?? 0);
    byId("redeem").value = "0";
    renderCart();
});
byId("type").addEventListener("change", () => {
    byId("table-field").hidden = num("type") !== 0;
    if (num("type") !== 0) byId("table").value = "";
});
["discount", "redeem"].forEach(id => byId(id).addEventListener("input", renderCart));
byId("catalog-search").addEventListener("input", renderCatalog);
byId("catalog-search").addEventListener("keydown", event => {
    if (event.key !== "Enter") return;
    event.preventDefault();
    const barcode = event.currentTarget.value.trim().toLowerCase();
    const product = data.products.find(p => p.barcode?.toLowerCase() === barcode || p.sku.toLowerCase() === barcode);
    if (product) {
        addProduct(product.id);
        event.currentTarget.value = "";
        renderCatalog();
    }
});
byId("category-filters").addEventListener("click", event => {
    const target = event.target.closest("[data-category]");
    if (!target) return;
    category = target.dataset.category;
    byId("category-filters").querySelectorAll("button").forEach(control => {
        control.classList.toggle("btn-primary", control === target);
        control.classList.toggle("btn-outline-primary", control !== target);
    });
    renderCatalog();
});
byId("catalog").addEventListener("click", event => {
    const tile = event.target.closest("[data-product]");
    if (tile) addProduct(Number(tile.dataset.product));
});
byId("clear-table-bill").addEventListener("click", () => {
    activeTableBill = null;
    requestId = null;
    byId("table-bill-banner").hidden = true;
    byId("type").disabled = false;
    byId("table-field").hidden = num("type") !== 0;
    renderOpenBills();
    renderCart();
});

function renderOpenBills() {
    const section = byId("open-table-bills");
    const list = byId("open-table-list");
    list.replaceChildren();
    section.hidden = !openBills.length;
    for (const bill of openBills) {
        const btn = document.createElement("button");
        btn.type = "button";
        const selected = activeTableBill?.tableId === bill.tableId;
        btn.className = "btn btn-sm " + (selected ? "btn-primary" : "btn-outline-primary");
        btn.textContent = bill.tableName + " · " + bill.orders.length + " order(s) · " + money(cents(bill.unpaidTotal));
        btn.addEventListener("click", () => loadTableBill(bill.tableId));
        list.append(btn);
    }
}

function loadTableBill(tableId) {
    const bill = openBills.find(b => b.tableId === tableId);
    if (!bill) return;
    const baseItems = [];
    for (const o of bill.orders) {
        for (const it of o.items) {
            baseItems.push({ productName: it.productName, quantity: it.quantity, unitPrice: it.unitPrice, status: o.status });
        }
    }
    activeTableBill = {
        tableId: bill.tableId,
        tableName: bill.tableName,
        orderIds: bill.orders.map(o => o.orderId),
        baseItems
    };
    requestId = null;
    byId("type").value = "0";
    byId("type").disabled = true;
    byId("table-field").hidden = true;
    byId("table-bill-label").textContent = "Settling " + bill.tableName + " (" + bill.orders.length + " active order(s))";
    byId("table-bill-banner").hidden = false;
    renderOpenBills();
    renderCart();
}

async function refreshOpenBills() {
    try {
        const res = await fetch("/api/pos/table-orders", { cache: "no-store" });
        if (!res.ok) return;
        openBills = await res.json();
        renderOpenBills();
    } catch { /* ignore transient poll errors */ }
}

function renderCatalog() {
    const query = byId("catalog-search").value.trim().toLowerCase();
    let visible = 0;
    document.querySelectorAll("[data-product]").forEach(tile => {
        const p = stock.get(Number(tile.dataset.product));
        const matches = (!category || p.category === category) &&
            (!query || [p.name, p.sku, p.barcode].some(value => value?.toLowerCase().includes(query)));
        tile.hidden = !matches;
        if (matches) visible++;
    });
    byId("no-products").hidden = visible !== 0;
}
function addProduct(id) {
    const quantity = (cart.get(id) ?? 0) + 1;
    if (quantity > Math.min(stock.get(id).stock, 100)) return;
    cart.set(id, quantity);
    renderCart();
}
function calculate() {
    const baseSubtotal = activeTableBill
        ? activeTableBill.baseItems.reduce((sum, it) => sum + cents(it.unitPrice) * it.quantity, 0)
        : 0;
    const extraSubtotal = [...cart].reduce((sum, [id, q]) => sum + cents(stock.get(id).sellingPrice) * q, 0);
    const subtotal = baseSubtotal + extraSubtotal;
    const discount = Math.round(subtotal * cents(num("discount")) / 10000) + num("redeem") * cents(settings.pointValue);
    const net = subtotal - discount;
    if (net <= 0) return { subtotal, discount, service: 0, tax: 0, total: net };
    const service = Math.round(net * cents(settings.servicePercent) / 10000);
    const tax = Math.round((net + service) * cents(settings.taxPercent) / 10000);
    return { subtotal, discount, service, tax, total: net + service + tax };
}
function renderCart() {
    const lines = byId("cart-lines");
    lines.replaceChildren();
    const hasBase = activeTableBill && activeTableBill.baseItems.length > 0;
    if (!cart.size && !hasBase) {
        const empty = document.createElement("p");
        empty.className = "empty";
        empty.textContent = "Add products to start an order.";
        lines.append(empty);
    }
    if (hasBase) {
        for (const it of activeTableBill.baseItems) {
            const row = document.createElement("div");
            row.className = "cart-line";
            const caption = document.createElement("div");
            const title = document.createElement("strong");
            title.textContent = it.quantity + " × " + it.productName;
            const cost = document.createElement("small");
            cost.textContent = money(cents(it.unitPrice) * it.quantity) + " · Table order";
            caption.append(title, cost);
            const tag = document.createElement("span");
            tag.className = "badge text-bg-light";
            tag.textContent = "Ordered";
            row.append(caption, tag);
            lines.append(row);
        }
    }
    for (const [id, quantity] of cart) {
        const p = stock.get(id);
        const row = document.createElement("div");
        row.className = "cart-line";
        const caption = document.createElement("div");
        const title = document.createElement("strong");
        title.textContent = p.name;
        const cost = document.createElement("small");
        cost.textContent = money(cents(p.sellingPrice) * quantity) + (activeTableBill ? " · Add-on" : "");
        caption.append(title, cost);
        const actions = document.createElement("div");
        actions.className = "qty";
        const minus = button("−", "Decrease " + p.name, () => {
            if (quantity === 1) cart.delete(id); else cart.set(id, quantity - 1);
            renderCart();
        });
        const plus = button("+", "Increase " + p.name, () => addProduct(id));
        plus.disabled = quantity >= Math.min(p.stock, 100);
        const remove = button("×", "Remove " + p.name, () => { cart.delete(id); renderCart(); });
        actions.append(minus, String(quantity), plus, remove);
        row.append(caption, actions);
        lines.append(row);
    }
    const totals = calculate();
    const baseUnits = activeTableBill ? activeTableBill.baseItems.reduce((sum, it) => sum + it.quantity, 0) : 0;
    const units = baseUnits + [...cart.values()].reduce((sum, quantity) => sum + quantity, 0);
    byId("cart-count").textContent = units === 1 ? "1 item" : units + " items";
    byId("payment-label").textContent = totals.total > 0 ? "Collect " + money(totals.total) : "Collect payment";
    const summary = byId("totals");
    summary.replaceChildren();
    for (const [key, label] of [["subtotal", "Subtotal"], ["discount", "Discount"], ["service", "Service"], ["tax", "Tax"], ["total", "Total"]]) {
        const row = document.createElement("div");
        const name = document.createElement("dt");
        const value = document.createElement("dd");
        name.textContent = label;
        value.textContent = money(totals[key]);
        row.append(name, value);
        summary.append(row);
    }
    const hasItems = cart.size > 0 || hasBase;
    byId("payment-open").disabled = !hasItems || totals.total <= 0;
    byId("checkout-message").textContent = totals.total <= 0 && hasItems ? "Discount must leave a positive balance." : "";
}
function addPayment(amount = "") {
    const row = document.createElement("div");
    row.className = "payment-line";
    const method = document.createElement("select");
    method.className = "form-select";
    method.setAttribute("aria-label", "Payment method");
    ["Cash", "Card", "Mobile wallet", "Bank transfer"].forEach((name, i) => method.add(new Option(name, i)));
    const value = document.createElement("input");
    Object.assign(value, { className: "form-control", type: "number", placeholder: "Amount", min: ".01", step: ".01", value: amount, required: true });
    value.setAttribute("aria-label", "Payment amount");
    const reference = document.createElement("input");
    Object.assign(reference, { className: "form-control", placeholder: "Transaction reference", maxLength: 120, hidden: true });
    reference.setAttribute("aria-label", "Transaction reference");
    method.addEventListener("change", () => { reference.hidden = method.value === "0"; reference.required = !reference.hidden; });
    const entry = { method, value, reference };
    row.append(method, value, button("×", "Remove payment", () => {
        if (paymentRows.length === 1) return;
        paymentRows = paymentRows.filter(p => p !== entry);
        row.remove();
    }), reference);
    paymentRows.push(entry);
    payments.append(row);
}
checkout.addEventListener("submit", event => {
    event.preventDefault();
    if ((!cart.size && !activeTableBill) || calculate().total <= 0) return;
    const amount = calculate().total;
    byId("amount-due").textContent = money(amount);
    byId("payment-error").textContent = "";
    payments.replaceChildren();
    paymentRows = [];
    addPayment((amount / 100).toFixed(2));
    dialog.showModal();
});
byId("payment-close").addEventListener("click", () => { if (!pending) dialog.close(); });
dialog.addEventListener("cancel", event => { if (pending) event.preventDefault(); });
byId("split").addEventListener("click", () => { if (!pending && paymentRows.length < 5) addPayment(); });
byId("balance").addEventListener("click", () => {
    if (pending) return;
    const paid = paymentRows.slice(0, -1).reduce((sum, p) => sum + cents(p.value.value), 0);
    paymentRows.at(-1).value.value = (Math.max(0, calculate().total - paid) / 100).toFixed(2);
});
byId("payment-form").addEventListener("submit", async event => {
    event.preventDefault();
    if (pending) return;
    requestId ??= crypto.randomUUID();
    const tenderLines = paymentRows.map(p => ({ method: Number(p.method.value), amount: Number(p.value.value), reference: p.reference.value || null }));
    if (tenderLines.reduce((sum, p) => sum + cents(p.amount), 0) !== calculate().total) {
        byId("payment-error").textContent = "Payment amounts must add up to the amount due.";
        return;
    }

    const endpoint = activeTableBill ? "/api/orders/settle-table" : "/api/orders";
    const payload = activeTableBill ? {
        requestId,
        tableId: activeTableBill.tableId,
        orderIds: activeTableBill.orderIds,
        customerId: num("customer") || null,
        notes: byId("notes").value,
        priority: byId("priority").checked,
        discountPercent: num("discount"),
        redeemPoints: num("redeem"),
        extraItems: [...cart].map(([productId, quantity]) => ({ productId, quantity })),
        payments: tenderLines
    } : {
        requestId,
        type: num("type"),
        tableId: num("table") || null,
        customerId: num("customer") || null,
        priority: byId("priority").checked,
        notes: byId("notes").value,
        discountPercent: num("discount"),
        redeemPoints: num("redeem"),
        items: [...cart].map(([productId, quantity]) => ({ productId, quantity })),
        payments: tenderLines
    };

    pending = true;
    const submit = byId("submit-payment");
    submit.disabled = true;
    submit.textContent = "Recording payment…";
    byId("payment-error").textContent = "";
    try {
        const response = await fetch(endpoint, {
            method: "POST", headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": checkout.querySelector("[name=__RequestVerificationToken]").value },
            body: JSON.stringify(payload)
        });
        if (response.status === 401) throw new Error("Your session expired. Check order history after signing in again.");
        const result = await response.json();
        if (!response.ok) throw new Error(result.message ?? "Checkout could not be confirmed. Check order history before collecting again.");
        window.location.assign(result.url);
    } catch (error) {
        byId("payment-error").textContent = error instanceof SyntaxError
            ? "Checkout could not be confirmed. Check order history or retry this order without collecting again." : error.message;
    } finally {
        pending = false;
        submit.disabled = false;
        submit.textContent = "Record payment and open receipt";
    }
});

renderOpenBills();
if (data.selectedTableId) loadTableBill(Number(data.selectedTableId));
renderCart();
setInterval(refreshOpenBills, 8000);
