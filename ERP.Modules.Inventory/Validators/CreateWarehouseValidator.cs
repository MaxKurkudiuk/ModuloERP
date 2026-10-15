using ERP.Modules.Inventory.Entities;
using FluentValidation;

namespace ERP.Modules.Inventory.Validators;

public class CreateWarehouseValidator : AbstractValidator<Warehouse>
{
    public CreateWarehouseValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Назва складу не може бути порожньою.")
            .Length(3, 100).WithMessage("Назва складу повинна містити від 3 до 100 символів.")
            .Must(n => !WarehouseNameGuard.IsGibberish(n))
            .WithMessage("Назва складу виглядає як випадковий набір символів.");
    }
}
