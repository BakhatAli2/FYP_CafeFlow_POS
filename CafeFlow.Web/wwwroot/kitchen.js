"use strict";
const board = document.querySelector("#kitchen-board");
let busy = false;
board.addEventListener("submit", () => { busy = true; });
async function refresh() {
    if (busy || board.contains(document.activeElement)) return;
    try {
        const response = await fetch(board.dataset.url, { cache: "no-store" });
        if (response.redirected) { location.assign(response.url); return; }
        if (!response.ok) throw new Error("Kitchen board is temporarily unavailable.");
        const html = await response.text();
        if (!busy && !board.contains(document.activeElement)) board.innerHTML = html;
    } catch (error) {
        if (!board.querySelector(".kitchen-lanes")) board.textContent = error.message;
    } finally {
        board.setAttribute("aria-busy", "false");
    }
}
refresh();
setInterval(refresh, 5000);
