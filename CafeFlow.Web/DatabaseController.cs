using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace CafeFlow.Web;

[Authorize(Roles = Roles.Admin)]
public sealed class DatabaseController(Store store, IServiceProvider services, IConfiguration configuration) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var sqlReady = await store.Database.CanConnectAsync(cancellationToken);
        var activity = services.GetService<IMongoCollection<AuditDocument>>();
        long? count = null;
        var mongoStatus = activity is null ? "Setup required" : "Unavailable";
        if (activity is not null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                count = await activity.EstimatedDocumentCountAsync(cancellationToken: timeout.Token);
                mongoStatus = "Connected";
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException ||
                ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                mongoStatus = "Unavailable";
            }
        }

        return View(new DatabaseStatus(sqlReady, mongoStatus, count,
            configuration["MongoAudit:Database"] ?? "cafeflow_audit"));
    }
}

public sealed record DatabaseStatus(bool SqlReady, string MongoStatus, long? ActivityCount, string MongoDatabase);
