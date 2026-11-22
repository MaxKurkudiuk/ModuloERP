using ERP.Modules.CRM.DTOs;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

public class CreateInteractionValidator : AbstractValidator<CreateInteractionDto>
{
    // Small allowance so a client clock a few seconds ahead is not rejected.
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public CreateInteractionValidator()
    {
        RuleFor(x => x.Type)
            .IsInEnum().WithMessage("Невідомий тип взаємодії.");

        RuleFor(x => x.Subject)
            .NotEmpty().WithMessage("Тема взаємодії є обов'язковою.")
            .MaximumLength(200).WithMessage("Тема не може перевищувати 200 символів.");

        RuleFor(x => x.Notes)
            .MaximumLength(2000).WithMessage("Нотатки не можуть перевищувати 2000 символів.");

        RuleFor(x => x.OccurredAt)
            .Must(value => value is null || ToUtc(value.Value) <= DateTime.UtcNow + FutureTolerance)
            .WithMessage("Дата взаємодії не може бути в майбутньому.");
    }

    // Same rule as the services: Npgsql rejects Unspecified-Kind dates against
    // timestamptz, so treat a missing offset as UTC rather than local.
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
