using ERP.Modules.CRM.DTOs;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

public class CustomerQuoteValidator : AbstractValidator<CustomerQuoteRequestDto>
{
    public CustomerQuoteValidator()
    {
        RuleFor(x => x.Subtotal)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Сума замовлення не може бути від'ємною.");

        RuleFor(x => x.RedeemPoints)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Кількість балів не може бути від'ємною.");
    }
}
