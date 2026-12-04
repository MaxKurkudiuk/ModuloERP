using ERP.Core.CQRS;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Services;
using MediatR;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Read-model diagnostics (Stage 22, Step 5). Counts, checkpoint state and the
/// unprojected movement lag for every projection; the computation lives in
/// <see cref="ReadModelStatusService"/> because the rebuild/backfill code needs
/// the same view.
/// </summary>
public sealed record GetReadModelStatusQuery : IQuery<ReadModelStatusDto>;

public sealed class GetReadModelStatusQueryHandler(ReadModelStatusService status)
    : IRequestHandler<GetReadModelStatusQuery, ReadModelStatusDto>
{
    private readonly ReadModelStatusService _status = status;

    public Task<ReadModelStatusDto> Handle(
        GetReadModelStatusQuery request, CancellationToken cancellationToken)
        => _status.GetStatusAsync(cancellationToken);
}
