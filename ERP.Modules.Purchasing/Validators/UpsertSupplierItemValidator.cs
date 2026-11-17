using ERP.Modules.Purchasing.DTOs;
using FluentValidation;

namespace ERP.Modules.Purchasing.Validators;

public class UpsertSupplierItemValidator : AbstractValidator<UpsertSupplierItemDto>
{
    public UpsertSupplierItemValidator()
    {
        RuleFor(x => x.UnitCost)
            .GreaterThan(0).WithMessage("Ціна має бути більше 0.");

        RuleFor(x => x.MinOrderQuantity)
            .GreaterThan(0).WithMessage("Мінімальна кількість має бути більше 0.");

        RuleFor(x => x.LeadTimeDays)
            .GreaterThanOrEqualTo(0).WithMessage("Термін доставки не може бути від'ємним.")
            .When(x => x.LeadTimeDays.HasValue);
    }
}
