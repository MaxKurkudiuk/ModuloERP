using ERP.Modules.Inventory.DTOs;
using FluentValidation;

namespace ERP.Modules.Inventory.Validators;

public class TransferStockValidator : AbstractValidator<TransferStockDto>
{
    public TransferStockValidator()
    {
        RuleFor(x => x.FromWarehouseId)
            .GreaterThan(0).WithMessage("Оберіть склад-відправник.");

        RuleFor(x => x.ToWarehouseId)
            .GreaterThan(0).WithMessage("Оберіть склад-отримувач.")
            .NotEqual(x => x.FromWarehouseId).WithMessage("Склади відправник і отримувач мають відрізнятися.");

        RuleFor(x => x.ItemId)
            .GreaterThan(0).WithMessage("Оберіть товар.");

        RuleFor(x => x.Quantity)
            .GreaterThan(0).WithMessage("Кількість має бути більшою за нуль.");
    }
}
