using ERP.Core.DTOs;
using ERP.Core.Messaging;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Shared keyset paging over the Stage 23 integration-event journal (Stage 31
/// Крок 3): replays every row of the given contract types from the beginning,
/// handing the caller one ordered page at a time. Used by the rebuild
/// (whole-journal replay), the reconcile (latest-fact scan) and the safety-net
/// sweep (watermark reads — it pages with its own cursor logic). Pages are
/// ordered by <c>(OccurredAt, Id)</c>, so the caller sees facts in journal
/// order; a page smaller than the batch size means the journal is exhausted.
/// </summary>
public static class JournalReplayer
{
    public static async Task ReplayAsync(
        IIntegrationEventJournal journal,
        IReadOnlyCollection<string> typeNames,
        int batchSize,
        Func<IReadOnlyList<OutboxMessageDto>, CancellationToken, Task> handlePage,
        CancellationToken cancellationToken)
    {
        var take = Math.Max(batchSize, 1);
        DateTime? cursorAt = null;
        Guid? cursorId = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = await journal.ReadByTypesAsync(
                typeNames, cursorAt, cursorId, take, cancellationToken);

            if (page.Count == 0)
            {
                return;
            }

            await handlePage(page, cancellationToken);

            var last = page[^1];
            cursorAt = last.OccurredAt;
            cursorId = last.Id;

            if (page.Count < take)
            {
                return;
            }
        }
    }
}
