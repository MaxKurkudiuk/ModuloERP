using ERP.Core.DTOs;
using FluentValidation;

namespace ERP.Core.Validators;

public class ChangePasswordValidator : AbstractValidator<ChangePasswordDto>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("Введіть поточний пароль.");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Введіть новий пароль.")
            .MinimumLength(8).WithMessage("Новий пароль повинен містити щонайменше 8 символів.")
            .Matches("[0-9]").WithMessage("Новий пароль повинен містити щонайменше одну цифру.")
            .Matches("[^a-zA-Z0-9]").WithMessage("Новий пароль повинен містити щонайменше один спеціальний символ.");

        RuleFor(x => x.ConfirmNewPassword)
            .NotEmpty().WithMessage("Підтвердіть новий пароль.")
            .Equal(x => x.NewPassword).WithMessage("Паролі не збігаються.");
    }
}
