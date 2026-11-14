using ERP.Modules.Finance.DTOs;
using FluentValidation;

namespace ERP.Modules.Finance.Validators;

public class RefreshRatesValidator : AbstractValidator<RefreshRatesDto>
{
    public RefreshRatesValidator()
    {
        RuleFor(x => x.CurrencyCode)
            .MaximumLength(10).WithMessage("Код валюти не може перевищувати 10 символів.")
            .When(x => !string.IsNullOrWhiteSpace(x.CurrencyCode));

        RuleFor(x => x.Date)
            .LessThanOrEqualTo(DateTime.UtcNow.AddDays(1)).WithMessage("Дата не може бути з майбутнього.")
            .When(x => x.Date.HasValue);
    }
}
