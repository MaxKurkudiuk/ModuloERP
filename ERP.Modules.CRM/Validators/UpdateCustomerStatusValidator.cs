using ERP.Modules.CRM.DTOs;
using FluentValidation;

namespace ERP.Modules.CRM.Validators;

public class UpdateCustomerStatusValidator : AbstractValidator<UpdateCustomerStatusDto>
{
    public UpdateCustomerStatusValidator()
    {
        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("Невідомий статус клієнта.");
    }
}
