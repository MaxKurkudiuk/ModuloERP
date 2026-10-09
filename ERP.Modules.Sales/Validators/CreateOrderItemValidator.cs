using ERP.Modules.Sales.DTOs;
using FluentValidation;

namespace ERP.Modules.Sales.Validators;

public class CreateOrderItemValidator : AbstractValidator<CreateOrderItemDto>
{
    public CreateOrderItemValidator()
    {
        RuleFor(x => x.ItemId)
            .GreaterThan(0).WithMessage("Id товару має бути більшим за нуль.");

        RuleFor(x => x.Quantity)
            .GreaterThan(0).WithMessage("Кількість товару має бути більшою за нуль.");
    }
}
