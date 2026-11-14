using ERP.Modules.Finance.DTOs;
using FluentValidation;

namespace ERP.Modules.Finance.Validators;

public class UpdateInvoiceStatusValidator : AbstractValidator<UpdateInvoiceStatusDto>
{
    public UpdateInvoiceStatusValidator()
    {
        RuleFor(x => x.Status)
            .NotEmpty().WithMessage("Статус є обов'язковим.")
            .Must(s => s == "Paid" || s == "Void")
            .WithMessage("Недійсний статус. Дозволені значення: Paid, Void.");
    }
}
