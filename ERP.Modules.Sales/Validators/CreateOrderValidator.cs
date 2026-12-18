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

        // Stage 28 (Крок 5): optional delivery prefill - validated only when
        // the client actually sends the fields.
        RuleFor(x => x.ShippingProviderId)
            .GreaterThan(0).When(x => x.ShippingProviderId.HasValue)
            .WithMessage("Ідентифікатор провайдера доставки має бути додатним.");

        RuleFor(x => x.DeliveryCost)
            .GreaterThanOrEqualTo(0).When(x => x.DeliveryCost.HasValue)
            .WithMessage("Вартість доставки не може бути від'ємною.");

        RuleForEach(x => x.Items).SetValidator(new CreateOrderItemValidator());
    }
}
