using ERP.Modules.CRM.DTOs;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

public class AdjustPointsValidator : AbstractValidator<AdjustPointsDto>
{
    public AdjustPointsValidator()
    {
        RuleFor(x => x.Points)
            .NotEqual(0)
            .WithMessage("Сума коригування не може дорівнювати нулю.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithMessage("Вкажіть причину коригування.")
            .MaximumLength(500)
            .WithMessage("Причина не може перевищувати 500 символів.");
    }
}
