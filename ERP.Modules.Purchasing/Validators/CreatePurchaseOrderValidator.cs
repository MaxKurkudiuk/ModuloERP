using ERP.Modules.Purchasing.DTOs;
using FluentValidation;

namespace ERP.Modules.Purchasing.Validators;

public class CreatePurchaseOrderValidator : AbstractValidator<CreatePurchaseOrderDto>
{
    public CreatePurchaseOrderValidator()
    {
        RuleFor(x => x.SupplierId)
            .GreaterThan(0).WithMessage("Постачальник є обов'язковим.");

        RuleFor(x => x.WarehouseId)
            .GreaterThan(0).WithMessage("Склад є обов'язковим.");

        RuleFor(x => x.ExpectedDeliveryDate)
            .Must(date => date >= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1))
            .WithMessage("Очікувана дата доставки не може бути в минулому.")
            .When(x => x.ExpectedDeliveryDate.HasValue);

        RuleFor(x => x.Notes)
            .MaximumLength(1000).WithMessage("Нотатки не можуть перевищувати 1000 символів.");

        RuleFor(x => x.Items)
            .NotNull().WithMessage("Додайте хоча б одну позицію.")
            .Must(items => items is { Count: > 0 })
            .WithMessage("Додайте хоча б одну позицію.")
            .Must(items => items is { Count: <= 100 })
            .WithMessage("Замовлення може містити максимум 100 позицій.");

        RuleForEach(x => x.Items)
            .SetValidator(new CreatePurchaseOrderItemValidator());
    }
}

public class CreatePurchaseOrderItemValidator : AbstractValidator<CreatePurchaseOrderItemDto>
{
    public CreatePurchaseOrderItemValidator()
    {
        RuleFor(x => x.ItemId)
            .GreaterThan(0).WithMessage("Товар є обов'язковим.");

        RuleFor(x => x.Quantity)
            .GreaterThan(0).WithMessage("Кількість має бути більше 0.");

        RuleFor(x => x.UnitCost)
            .GreaterThanOrEqualTo(0).WithMessage("Ціна не може бути від'ємною.")
            .When(x => x.UnitCost.HasValue);
    }
}
