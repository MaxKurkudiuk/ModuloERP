using ERP.Modules.Purchasing.DTOs;
using FluentValidation;

namespace ERP.Modules.Purchasing.Validators;

public class SaveReorderRuleValidator : AbstractValidator<SaveReorderRuleDto>
{
    public SaveReorderRuleValidator()
    {
        RuleFor(x => x.WarehouseId)
            .GreaterThan(0).WithMessage("Оберіть склад.");

        RuleFor(x => x.ItemId)
            .GreaterThan(0).WithMessage("Оберіть товар.");

        RuleFor(x => x.SupplierId)
            .GreaterThan(0).WithMessage("Оберіть постачальника.");

        RuleFor(x => x.MinQuantity)
            .GreaterThanOrEqualTo(0).WithMessage("Поріг не може бути від'ємним.");

        RuleFor(x => x.TargetQuantity)
            .GreaterThan(x => x.MinQuantity)
            .WithMessage("Цільовий залишок має бути більшим за поріг.");
    }
}
