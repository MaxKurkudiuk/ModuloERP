using ERP.Core.DTOs;
using FluentValidation;

namespace ERP.Core.Validators;

public class CreateItemValidator : AbstractValidator<CreateItemDto>
{
    public CreateItemValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Назва товару обов'язкова.")
            .Length(3, 255).WithMessage("Назва товару повинна містити від 3 до 255 символів.");

        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Артикул обов'язковий.")
            .MaximumLength(64).WithMessage("Артикул повинен містити до 64 символів.");

        RuleFor(x => x.BasePrice)
            .GreaterThanOrEqualTo(0).WithMessage("Ціна не може бути від'ємною.");
    }
}
