using ERP.Modules.Sales.DTOs;
using FluentValidation;

namespace ERP.Modules.Sales.Validators;

public class CreateOrderValidator : AbstractValidator<CreateOrderDto>
{
    public CreateOrderValidator()
    {
        RuleFor(x => x.CustomerId)
            .GreaterThan(0).WithMessage("Оберіть клієнта для замовлення.");

        RuleFor(x => x.RedeemPoints)
            .GreaterThanOrEqualTo(0).WithMessage("Кількість балів не може бути від'ємною.");

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Замовлення повинно містити хоча б одну позицію.");

        RuleFor(x => x.WarehouseId)
            .GreaterThan(0).WithMessage("Оберіть склад для відвантаження.");

        RuleForEach(x => x.Items).SetValidator(new CreateOrderItemValidator());
    }
}
