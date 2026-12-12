"use strict";
const chartData = JSON.parse(document.querySelector("#dashboard-data").textContent);
const blue = "#ad79ff";
if (typeof Chart !== "undefined") Chart.defaults.color = "#b6b0d0";
const palette = [blue, "#4dd6b4", "#53a2ff", "#e475a6", "#f6b96e", "#7895cc"];
draw("daily-chart", chartData.revenueDays, "line");
draw("weekly-chart", chartData.revenueWeeks, "bar");
draw("monthly-chart", chartData.revenueMonths, "bar");
draw("tenders-chart", chartData.tenders, "doughnut", "count");
draw("status-chart", chartData.statuses, "doughnut", "count");
function draw(id, rows, type, metric = "amount") {
    const canvas = document.getElementById(id);
    if (typeof Chart === "undefined" || rows.length === 0) {
        canvas.parentNode.textContent = rows.length ? "Chart library unavailable." : "No activity in this period.";
        return;
    }
    const round = type === "doughnut";
    new Chart(canvas, {
        type,
        data: { labels: rows.map(row => row.name), datasets: [{
            data: rows.map(row => row[metric]), backgroundColor: round ? palette : type === "line" ? gradient(canvas) : blue,
            borderColor: blue, borderWidth: round ? 0 : 2, borderRadius: 4, pointRadius: 2, fill: type === "line", tension: .26
        }] },
        options: { responsive: true, maintainAspectRatio: false, plugins: { legend: { display: round, position: "bottom" } },
            ...(round ? {} : { scales: { x: { grid: { display: false }, ticks: { maxTicksLimit: 8 } }, y: { beginAtZero: true, grid: { color: "#2b2b44" } } } }) }
    });
}

function gradient(canvas) {
    const fill = canvas.getContext("2d").createLinearGradient(0, 0, 0, 240);
    fill.addColorStop(0, "#8851f0a6");
    fill.addColorStop(1, "#8851f000");
    return fill;
}
