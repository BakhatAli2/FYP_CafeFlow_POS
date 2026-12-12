"use strict";
const byId = id => document.getElementById(id);
const app = byId("qr-app");
const token = app.dataset.token;
const data = JSON.parse(byId("qr-menu-data").textContent);
const products = new Map(data.products.map(p => [p.id, p]));
const settings = data.settings;
const cart = new Map();
let category = "";
let submitting = false;
let requestId = null;

const cents = amount => Math.round((Number(amount) + Number.EPSILON) * 100);
const money = amount => settings.currency + " " + (amount / 100).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const statusLabels = {
    PendingWaiter: "Waiting for waiter confirmation",
    SentToKitchen: "Confirmed · Sent to kitchen",
    Preparing: "Preparing in kitchen",
    Ready: "Ready · Coming to your table",
    Served: "Served at table",
    Completed: "Completed & Paid"
};

function renderCatalog() {
    const query = byId("qr-search").value.trim().toLowerCase();
    let visible = 0;
    document.querySelectorAll("#qr-catalog [data-product]").forEach(card => {
        const p = products.get(Number(card.dataset.product));
        const match = (!category || p.category === category) && (!query || p.name.toLowerCase().includes(query));
        card.hidden = !match;
        if (match) visible++;
    });
    byId("qr-empty").hidden = visible !== 0;
}

byId("qr-search").addEventListener("input", renderCatalog);
byId("qr-categories").addEventListener("click", event => {
    const btn = event.target.closest("[data-category]");
    if (!btn) return;
    category = btn.dataset.category;
    byId("qr-categories").querySelectorAll("button").forEach(b => {
        b.classList.toggle("btn-primary", b === btn);
        b.classList.toggle("btn-outline-primary", b !== btn);
    });
    renderCatalog();
});

byId("qr-catalog").addEventListener("click", event => {
    const btn = event.target.closest("[data-add]");
    if (!btn) return;
    const id = Number(btn.dataset.add);
    const p = products.get(id);
    const next = (cart.get(id) ?? 0) + 1;
    if (next <= Math.min(p.stock, 100)) {
        cart.set(id, next);
        renderCart();
    }
});

function qtyBtn(text, label, onClick) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "btn btn-sm btn-light";
    b.textContent = text;
    b.setAttribute("aria-label", label);
    b.addEventListener("click", onClick);
    return b;
}

function renderCart() {
    const lines = byId("qr-cart-lines");
    lines.replaceChildren();
    if (!cart.size) {
        const empty = document.createElement("p");
        empty.className = "empty";
        empty.textContent = "Tap Add on items above to start ordering.";
        lines.append(empty);
    }
    let subtotal = 0;
    let units = 0;
    for (const [id, qty] of cart) {
        const p = products.get(id);
        subtotal += cents(p.sellingPrice) * qty;
        units += qty;
        const row = document.createElement("div");
        row.className = "cart-line";
        const info = document.createElement("div");
        const name = document.createElement("strong");
        name.textContent = p.name;
        const price = document.createElement("small");
        price.textContent = money(cents(p.sellingPrice) * qty);
        info.append(name, price);
        const controls = document.createElement("div");
        controls.className = "qty";
        const minus = qtyBtn("−", "Decrease " + p.name, () => {
            if (qty === 1) cart.delete(id); else cart.set(id, qty - 1);
            renderCart();
        });
        const plus = qtyBtn("+", "Increase " + p.name, () => {
            if (qty < Math.min(p.stock, 100)) { cart.set(id, qty + 1); renderCart(); }
        });
        plus.disabled = qty >= Math.min(p.stock, 100);
        controls.append(minus, String(qty), plus);
        row.append(info, controls);
        lines.append(row);
    }

    const service = subtotal > 0 ? Math.round(subtotal * cents(settings.servicePercent) / 10000) : 0;
    const tax = subtotal > 0 ? Math.round((subtotal + service) * cents(settings.taxPercent) / 10000) : 0;
    const total = subtotal + service + tax;
    byId("qr-cart-badge").textContent = units === 1 ? "1 item" : units + " items";

    const totalsEl = byId("qr-totals");
    totalsEl.replaceChildren();
    for (const [label, val] of [["Subtotal", subtotal], ["Service", service], ["Tax", tax], ["Estimated total", total]]) {
        const d = document.createElement("div");
        const dt = document.createElement("dt");
        const dd = document.createElement("dd");
        dt.textContent = label;
        dd.textContent = money(val);
        d.append(dt, dd);
        totalsEl.append(d);
    }
    byId("qr-submit").disabled = submitting || cart.size === 0;
}

function renderTracker(orders) {
    const section = byId("order-tracker");
    const list = byId("tracker-list");
    list.replaceChildren();
    section.hidden = !orders || orders.length === 0;
    if (!orders || !orders.length) return;
    for (const o of orders) {
        const card = document.createElement("article");
        card.className = "qr-status-card";
        const head = document.createElement("div");
        head.className = "d-flex justify-content-between align-items-center gap-2";
        const num = document.createElement("strong");
        num.textContent = "#" + o.id + " · " + o.currency + " " + Number(o.total).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        const badge = document.createElement("span");
        badge.className = "badge text-bg-light";
        badge.textContent = statusLabels[o.status] ?? o.status;
        head.append(num, badge);

        const ul = document.createElement("ul");
        ul.className = "qr-status-items";
        for (const it of o.items) {
            const li = document.createElement("li");
            li.textContent = it.quantity + " × " + it.productName + " (" + it.status + ")";
            ul.append(li);
        }
        card.append(head, ul);
        if (o.isPaid) {
            const paid = document.createElement("div");
            paid.className = "small muted mt-1";
            paid.textContent = "Payment recorded";
            card.append(paid);
        }
        list.append(card);
    }
}

async function pollStatus() {
    try {
        const res = await fetch("/api/table-orders/" + encodeURIComponent(token) + "/status", { cache: "no-store" });
        if (res.ok) renderTracker(await res.json());
    } catch { /* ignore transient offline polls */ }
}

byId("qr-order-form").addEventListener("submit", async event => {
    event.preventDefault();
    if (submitting || cart.size === 0) return;
    submitting = true;
    requestId ??= crypto.randomUUID();
    const btn = byId("qr-submit");
    const feedback = byId("qr-feedback");
    btn.disabled = true;
    btn.textContent = "Sending order…";
    feedback.className = "";
    feedback.textContent = "";

    try {
        const payload = {
            requestId,
            guestName: byId("qr-guest").value.trim() || null,
            notes: byId("qr-notes").value.trim() || null,
            items: [...cart].map(([productId, quantity]) => ({ productId, quantity }))
        };
        const tokenInput = document.querySelector("#qr-order-form input[name=__RequestVerificationToken]");
        const res = await fetch("/api/table-orders/" + encodeURIComponent(token), {
            method: "POST",
            headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": tokenInput.value },
            body: JSON.stringify(payload)
        });
        const body = await res.json();
        if (!res.ok) throw new Error(body.message ?? "Could not send order.");
        cart.clear();
        requestId = null;
        byId("qr-notes").value = "";
        feedback.className = "alert alert-success py-2 px-3 mb-2";
        feedback.textContent = body.message;
        renderCart();
        await pollStatus();
        byId("order-tracker").scrollIntoView({ behavior: "smooth", block: "nearest" });
    } catch (err) {
        feedback.className = "alert alert-danger py-2 px-3 mb-2";
        feedback.textContent = err.message;
    } finally {
        submitting = false;
        btn.textContent = "Send order to waiter";
        renderCart();
    }
});

renderTracker(data.activeOrders);
renderCart();
setInterval(pollStatus, 5000);
