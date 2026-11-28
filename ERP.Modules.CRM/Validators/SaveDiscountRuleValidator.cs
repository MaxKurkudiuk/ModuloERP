using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Enums;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

public class SaveDiscountRuleValidator : AbstractValidator<SaveDiscountRuleDto>
{
    public SaveDiscountRuleValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .WithMessage("Вкажіть назву правила.")
            .MaximumLength(200)
            .WithMessage("Назва не може перевищувати 200 символів.");

        RuleFor(x => x.Type)
            .Must(t => Enum.IsDefined(t))
            .WithMessage("Невідомий тип знижки.");

        RuleFor(x => x.Value)
            .GreaterThan(0)
            .WithMessage("Значення знижки має бути більшим за нуль.");

        RuleFor(x => x.Value)
            .LessThanOrEqualTo(100)
            .When(x => x.Type == DiscountType.Percent)
            .WithMessage("Відсоткова знижка не може перевищувати 100%.");

        RuleFor(x => x.MinOrderAmount)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MinOrderAmount.HasValue)
            .WithMessage("Мінімальна сума замовлення не може бути від'ємною.");

        RuleFor(x => x.Priority)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Пріоритет не може бути від'ємним.");

        RuleFor(x => x.AppliesToTier)
            .Must(t => !t.HasValue || Enum.IsDefined(t.Value))
            .WithMessage("Невідомий рівень лояльності.");

        RuleFor(x => x.AppliesToSegment)
            .Must(s => !s.HasValue || Enum.IsDefined(s.Value))
            .WithMessage("Невідомий RFM-сегмент.");

        RuleFor(x => x.ValidTo)
            .Must((dto, validTo) =>
                !dto.ValidFrom.HasValue || !validTo.HasValue || validTo >= dto.ValidFrom)
            .WithMessage("Дата завершення не може бути раніше за дату початку.");
    }
}
