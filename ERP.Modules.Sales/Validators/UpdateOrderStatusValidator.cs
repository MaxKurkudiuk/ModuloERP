using ERP.Modules.Sales.DTOs;
using FluentValidation;

namespace ERP.Modules.Sales.Validators;

public class UpdateOrderStatusValidator : AbstractValidator<UpdateOrderStatusDto>
{
    public UpdateOrderStatusValidator()
    {
        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("Невідомий статус замовлення.");
    }
}
