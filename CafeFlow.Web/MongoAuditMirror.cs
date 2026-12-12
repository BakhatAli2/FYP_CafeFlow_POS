using CafeFlow.Infrastructure;
using Microsoft.EntityFrameworkCore;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace CafeFlow.Web;

internal sealed class MongoAuditMirror(
    IServiceScopeFactory scopes, IMongoCollection<AuditDocument> collection,
    ILogger<MongoAuditMirror> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await CopyHistory(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogWarning("MongoDB audit sync failed ({ErrorType}). CafeFlow will retry.", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task CopyHistory(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Store>();
        var upperBound = await db.AuditLogs.MaxAsync(entry => (int?)entry.Id, cancellationToken) ?? 0;
        var lastId = 0;
        while (lastId < upperBound)
        {
            var batch = await db.AuditLogs.AsNoTracking()
                .Where(entry => entry.Id > lastId && entry.Id <= upperBound)
                .OrderBy(entry => entry.Id).Take(250)
                .Select(entry => new AuditDocument(entry.Id, entry.Actor, entry.Action, entry.CreatedUtc))
                .ToListAsync(cancellationToken);
            if (batch.Count == 0) return;

            // Revisit the history on the next pass so later commits with lower IDs cannot be missed.
            var writes = batch.Select(entry => new UpdateOneModel<AuditDocument>(
                Builders<AuditDocument>.Filter.Eq(document => document.Id, entry.Id),
                Builders<AuditDocument>.Update
                    .SetOnInsert(document => document.Actor, entry.Actor)
                    .SetOnInsert(document => document.Action, entry.Action)
                    .SetOnInsert(document => document.CreatedUtc, DateTime.SpecifyKind(entry.CreatedUtc, DateTimeKind.Utc)))
                { IsUpsert = true });
            await collection.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);
            lastId = batch[^1].Id;
        }
    }
}

internal sealed record AuditDocument([property: BsonId] int Id, string Actor, string Action, DateTime CreatedUtc);
