using ERP.Modules.Finance.DTOs;
using FluentValidation;

namespace ERP.Modules.Finance.Validators;

public class CreateFinancialTransactionValidator : AbstractValidator<CreateFinancialTransactionDto>
{
    public CreateFinancialTransactionValidator()
    {
        RuleFor(x => x.Type)
            .Must(t => t == "Income" || t == "Expense")
            .WithMessage("Недійсний тип. Дозволені значення: Income, Expense.");

        RuleFor(x => x.Category)
            .Must(c => new[] { "Sales", "Rent", "Salary", "Purchase", "Refund", "Other" }.Contains(c))
            .WithMessage("Недійсна категорія.");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Сума має бути більше 0.");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("Валюта є обов'язковою.")
            .MaximumLength(10).WithMessage("Валюта не може перевищувати 10 символів.");

        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Опис не може перевищувати 500 символів.");

        RuleFor(x => x.OccurredAt)
            .LessThanOrEqualTo(DateTime.UtcNow.AddDays(1)).WithMessage("Дата не може бути з майбутнього.")
            .When(x => x.OccurredAt.HasValue);
    }
}
