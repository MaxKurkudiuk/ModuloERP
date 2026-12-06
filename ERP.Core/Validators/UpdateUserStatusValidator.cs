using ERP.Core.DTOs;
using ERP.Core.Enums;
using FluentValidation;

namespace ERP.Core.Validators;

/// <summary>
/// Stage 25: an administrator may only set <c>Active</c> or <c>Blocked</c>
/// through the status endpoint. Activation from <c>PendingApproval</c> uses the
/// same value, while unblocking is a separate endpoint.
/// </summary>
public class UpdateUserStatusValidator : AbstractValidator<UpdateUserStatusDto>
{
    public UpdateUserStatusValidator()
    {
        RuleFor(x => x.Status)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Вкажіть статус.")
            .Must(status => status is UserStatus.Active or UserStatus.Blocked)
            .WithMessage("Дозволені статуси: Active або Blocked.");
    }
}
