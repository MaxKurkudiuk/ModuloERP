using ERP.Core.DTOs;
using FluentValidation;

namespace ERP.Core.Validators;

/// <summary>
/// Stage 25: the role endpoint only accepts a known <c>UserRole</c> value.
/// The API has no JSON string enum converter, so the client sends a number and
/// <see cref="Enum.IsDefined{TEnum}(TEnum)"/> rejects out-of-range values.
/// </summary>
public class UpdateUserRoleValidator : AbstractValidator<UpdateUserRoleDto>
{
    public UpdateUserRoleValidator()
    {
        RuleFor(x => x.Role)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Вкажіть роль.")
            .IsInEnum().WithMessage("Невідома роль.");
    }
}
