using ERP.Core.CQRS;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Services;
using MediatR;

namespace ERP.Modules.Analytics.Commands;

/// <summary>
/// Rebuilds read models by replaying the Stage 23 integration journal (Stage
/// 22, Step 6; journal-driven since Stage 31 Крок 3). This is a write-side
/// command even though it only writes the analytics schema: it deletes and
/// repopulates whole projections, so it must not be modelled as a query. An
/// empty or null projection set rebuilds everything.
/// </summary>
public sealed record RebuildReadModelsCommand(IReadOnlyCollection<string>? Projections = null)
    : ICommand<ReadModelRebuildDto>;

public sealed class RebuildReadModelsCommandHandler(IReadModelRebuildService rebuild)
    : IRequestHandler<RebuildReadModelsCommand, ReadModelRebuildDto>
{
    private readonly IReadModelRebuildService _rebuild = rebuild;

    public Task<ReadModelRebuildDto> Handle(
        RebuildReadModelsCommand request, CancellationToken cancellationToken)
        => request.Projections is null or { Count: 0 }
            ? _rebuild.RebuildAllAsync(cancellationToken)
            : _rebuild.RebuildAsync(request.Projections, cancellationToken);
}
