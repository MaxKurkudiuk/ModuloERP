using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Enums;
using FluentValidation;

namespace ERP.Modules.Finance.Validators;

public class CreateFinancialTransactionValidator : AbstractValidator<CreateFinancialTransactionDto>
{
    public CreateFinancialTransactionValidator()
    {
        RuleFor(x => x.Type)
            .NotEmpty().WithMessage("Тип є обов'язковим.")
            .Must(t => t == "Income" || t == "Expense")
            .WithMessage("Недійсний тип. Дозволені значення: Income, Expense.");

        RuleFor(x => x.Category)
            .NotEmpty().WithMessage("Категорія є обов'язковою.")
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

        // Category must match type.
        RuleFor(x => x)
            .Must(x => IsCategoryValidForType(x.Type, x.Category))
            .WithMessage("Категорія не відповідає типу операції.");
    }

    private static bool IsCategoryValidForType(string type, string category)
    {
        var incomeCategories = new[] { "Sales", "Other" };
        var expenseCategories = new[] { "Rent", "Salary", "Purchase", "Refund", "Other" };

        return type switch
        {
            "Income" => incomeCategories.Contains(category),
            "Expense" => expenseCategories.Contains(category),
            _ => false,
        };
    }
}
