using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Services;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

// Shared by create and update. Ukrainian messages, mirroring the rest of the app.
public class SaveCustomerValidator : AbstractValidator<SaveCustomerDto>
{
    public SaveCustomerValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Ім'я клієнта є обов'язковим.")
            .MaximumLength(200).WithMessage("Ім'я не може перевищувати 200 символів.");

        RuleFor(x => x.Phone)
            .NotEmpty().WithMessage("Телефон клієнта є обов'язковим.")
            .Must(phone => PhoneNormalizer.TryNormalize(phone, out _))
            .WithMessage("Некоректний номер телефону. Очікується 0XXXXXXXXX або +380XXXXXXXXX.")
            .MaximumLength(32).WithMessage("Телефон не може перевищувати 32 символи.");

        RuleFor(x => x.Email)
            .MaximumLength(200).WithMessage("Email не може перевищувати 200 символів.")
            .EmailAddress().WithMessage("Некоректний формат email.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Address)
            .MaximumLength(500).WithMessage("Адреса не може перевищувати 500 символів.");

        RuleFor(x => x.Notes)
            .MaximumLength(1000).WithMessage("Нотатки не можуть перевищувати 1000 символів.");
    }
}
