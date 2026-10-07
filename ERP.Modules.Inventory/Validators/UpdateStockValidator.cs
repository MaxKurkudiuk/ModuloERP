using ERP.Modules.Inventory.Entities;
using FluentValidation;

namespace ERP.Modules.Inventory.Validators;

public class UpdateStockValidator : AbstractValidator<Stock>
{
    public UpdateStockValidator()
    {
        RuleFor(x => x.Quantity)
            .GreaterThanOrEqualTo(0).WithMessage("Кількість товару не може бути від'ємною.");
    }
}
