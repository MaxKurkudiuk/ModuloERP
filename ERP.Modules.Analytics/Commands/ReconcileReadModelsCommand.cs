using ERP.Core.CQRS;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Services;
using MediatR;

namespace ERP.Modules.Analytics.Commands;

/// <summary>
/// Repairs the read models from their sources (Stage 22, Step 6). Only the
/// analytics schema is written; missing or stale keys go back through the
/// projectors.
/// </summary>
public sealed record ReconcileReadModelsCommand : ICommand<ReadModelReconciliationDto>;

public sealed class ReconcileReadModelsCommandHandler(
    IReadModelReconciliationService reconciliation)
    : IRequestHandler<ReconcileReadModelsCommand, ReadModelReconciliationDto>
{
    private readonly IReadModelReconciliationService _reconciliation = reconciliation;

    public Task<ReadModelReconciliationDto> Handle(
        ReconcileReadModelsCommand request, CancellationToken cancellationToken)
        => _reconciliation.ReconcileAsync(cancellationToken);
}
