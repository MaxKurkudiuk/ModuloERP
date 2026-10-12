using ERP.Modules.Sales.DTOs;
using FluentValidation;

namespace ERP.Modules.Sales.Validators;

public class CreateOrderValidator : AbstractValidator<CreateOrderDto>
{
    public CreateOrderValidator()
    {
        RuleFor(x => x.CustomerInfo)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Інформація про клієнта обов'язкова.")
            .Must(HavePhone).WithMessage("Вкажіть телефон клієнта (поле 'Phone').");

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Замовлення повинно містити хоча б одну позицію.");

        RuleFor(x => x.WarehouseId)
            .GreaterThan(0).WithMessage("Оберіть склад для відвантаження.");

        RuleForEach(x => x.Items).SetValidator(new CreateOrderItemValidator());
    }

    private static bool HavePhone(Dictionary<string, string>? info)
        // Case-insensitive: JSON clients send camelCase ("phone"), C# samples use "Phone".
        => info is not null && info.Any(kv =>
            kv.Key.Equals("Phone", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(kv.Value));
}
