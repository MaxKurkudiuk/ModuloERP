using ERP.Modules.Purchasing.Constants;
using ERP.Modules.Purchasing.DTOs;
using FluentValidation;

namespace ERP.Modules.Purchasing.Validators;

public class SaveSupplierValidator : AbstractValidator<SaveSupplierDto>
{
    public SaveSupplierValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Код постачальника є обов'язковим.")
            .MaximumLength(32).WithMessage("Код не може перевищувати 32 символи.");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Назва постачальника є обов'язковою.")
            .MaximumLength(200).WithMessage("Назва не може перевищувати 200 символів.");

        RuleFor(x => x.ContactPerson)
            .MaximumLength(200).WithMessage("Контактна особа не може перевищувати 200 символів.");

        RuleFor(x => x.Email)
            .Matches(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")
            .WithMessage("Некоректна адреса електронної пошти.")
            .MaximumLength(200).WithMessage("Email не може перевищувати 200 символів.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Phone)
            .Matches(@"^[0-9+\-()\s]{5,50}$")
            .WithMessage("Некоректний номер телефону.")
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));

        RuleFor(x => x.Address)
            .MaximumLength(300).WithMessage("Адреса не може перевищувати 300 символів.");

        RuleFor(x => x.PaymentTermsDays)
            .GreaterThanOrEqualTo(0).WithMessage("Термін оплати не може бути від'ємним.");

        RuleFor(x => x.DeliveryTerms)
            .MaximumLength(200).WithMessage("Умови доставки не можуть перевищувати 200 символів.");

        RuleFor(x => x.MinOrderAmount)
            .GreaterThanOrEqualTo(0).WithMessage("Мінімальна сума замовлення не може бути від'ємною.");

        RuleFor(x => x.Currency)
            .Must(SupportedCurrencies.IsSupported)
            .WithMessage("Непідтримувана валюта. Дозволені: UAH, USD, EUR, PLN.");

        RuleFor(x => x.LeadTimeDays)
            .GreaterThanOrEqualTo(0).WithMessage("Термін доставки не може бути від'ємним.");

        RuleFor(x => x.Notes)
            .MaximumLength(1000).WithMessage("Нотатки не можуть перевищувати 1000 символів.");
    }
}
