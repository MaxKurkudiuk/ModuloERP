using ERP.Core.DTOs;
using FluentValidation;

namespace ERP.Core.Validators;

public class UpdateProfileValidator : AbstractValidator<UpdateProfileDto>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.FirstName)
            .NotEmpty().WithMessage("Введіть ім'я.")
            .MaximumLength(100).WithMessage("Ім'я не може перевищувати 100 символів.");

        RuleFor(x => x.LastName)
            .NotEmpty().WithMessage("Введіть прізвище.")
            .MaximumLength(100).WithMessage("Прізвище не може перевищувати 100 символів.");

        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Введіть email.")
            .MaximumLength(254).WithMessage("Email занадто довгий.");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Введіть коректний email.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}
