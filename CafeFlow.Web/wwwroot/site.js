"use strict";
const menu = document.querySelector(".menu-toggle");
menu?.addEventListener("click", () => {
    const open = document.body.classList.toggle("nav-open");
    menu.setAttribute("aria-expanded", String(open));
});
document.querySelectorAll("[data-print]").forEach(button => button.addEventListener("click", () => window.print()));
document.querySelectorAll("[data-confirm]").forEach(form => form.addEventListener("submit", event => {
    if (!window.confirm(form.dataset.confirm)) event.preventDefault();
}));
document.querySelectorAll(".flash").forEach(flash => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "btn-close";
    button.setAttribute("aria-label", "Dismiss notification");
    button.addEventListener("click", () => flash.remove());
    flash.append(button);
});
document.querySelectorAll("select[data-searchable]").forEach(select => {
    if (select.dataset.searchable !== "ready" && select.id === "customer") return;
    enhanceSelect(select);
});
function enhanceSelect(select) {
    if (select.options.length < 7) return;
    const options = [...select.options].map(option => option.cloneNode(true));
    const filter = document.createElement("input");
    filter.type = "search";
    filter.className = "form-control mb-1 select-search";
    filter.placeholder = "Filter choices";
    filter.setAttribute("aria-label", "Filter " + (select.labels[0]?.textContent ?? "choices"));
    select.before(filter);
    filter.addEventListener("input", () => {
        const current = select.value;
        const query = filter.value.trim().toLowerCase();
        const matches = options.filter(option => option.value === "" || option.value === current ||
            option.textContent.toLowerCase().includes(query));
        select.replaceChildren(...matches.map(option => option.cloneNode(true)));
        select.value = current;
    });
}

const currentRoute = window.location.pathname.toLowerCase().replace(/\/$/, "") || "/";
document.querySelectorAll(".sidebar nav a").forEach(link => {
    const path = new URL(link.href).pathname.toLowerCase().replace(/\/$/, "") || "/";
    if (currentRoute === path || (path.startsWith("/manage/") && currentRoute.startsWith(path + "/"))) {
        link.setAttribute("aria-current", "page");
    }
});

if ("serviceWorker" in navigator) {
    window.addEventListener("load", () => {
        navigator.serviceWorker.register("/sw.js").catch(() => { });
    });
}
