using ERP.Modules.Delivery.DTOs;
using FluentValidation;

namespace ERP.Modules.Delivery.Validators;

public class CreateShipmentValidator : AbstractValidator<CreateShipmentDto>
{
    public CreateShipmentValidator()
    {
        RuleFor(x => x.OrderId)
            .GreaterThan(0).WithMessage("Оберіть замовлення для доставки.");

        RuleFor(x => x.ProviderId)
            .GreaterThan(0).WithMessage("Оберіть службу доставки.");

        RuleFor(x => x.SenderCity)
            .NotEmpty().WithMessage("Вкажіть місто відправника.")
            .MaximumLength(100).WithMessage("Місто відправника занадто довге (до 100 символів).");

        RuleFor(x => x.RecipientCity)
            .NotEmpty().WithMessage("Вкажіть місто отримувача.")
            .MaximumLength(100).WithMessage("Місто отримувача занадто довге (до 100 символів).");

        RuleFor(x => x.RecipientAddress)
            .NotEmpty().WithMessage("Вкажіть адресу отримувача.")
            .MaximumLength(200).WithMessage("Адреса отримувача занадто довга (до 200 символів).");

        RuleFor(x => x.RecipientName)
            .MaximumLength(200).WithMessage("Ім'я отримувача занадто довге (до 200 символів).");

        RuleFor(x => x.RecipientPhone)
            .NotEmpty().WithMessage("Вкажіть телефон отримувача.")
            .MaximumLength(32).WithMessage("Телефон отримувача занадто довгий (до 32 символів).");

        RuleFor(x => x.WeightKg)
            .GreaterThan(0).WithMessage("Вага має бути більше 0.");

        RuleFor(x => x.Cost)
            .GreaterThanOrEqualTo(0).WithMessage("Вартість доставки не може бути від'ємною.");

        RuleFor(x => x.Comment)
            .MaximumLength(500).WithMessage("Коментар занадто довгий (до 500 символів).");
    }
}
