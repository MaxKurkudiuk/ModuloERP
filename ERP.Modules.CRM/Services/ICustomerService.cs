using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Customer base and interaction history (Stage 21, Step 2). Read methods are
/// available to every authenticated user (Sales needs the picker); write
/// methods are restricted at the controller level.
/// </summary>
public interface ICustomerService
{
    Task<PagedResult<CustomerListDto>> GetCustomersAsync(CustomerQuery query);
    Task<CustomerDetailsDto?> GetCustomerAsync(int id);
    Task<CustomerDetailsDto> CreateCustomerAsync(SaveCustomerDto dto);
    Task<CustomerDetailsDto> UpdateCustomerAsync(int id, SaveCustomerDto dto);
    Task<CustomerDetailsDto> UpdateStatusAsync(int id, CustomerStatus status);

    Task<IReadOnlyList<InteractionDto>> GetInteractionsAsync(int customerId);
    Task<InteractionDto> AddInteractionAsync(int customerId, CreateInteractionDto dto, string createdBy);

    Task<LoyaltyLedgerDto?> GetLoyaltyAsync(int customerId);

    /// <summary>
    /// Live pricing preview for the Sales order form (Stage 21, Step 4). Reads
    /// only; the amounts are the same ones Sales will persist on creation.
    /// </summary>
    Task<CustomerQuoteDto> GetQuoteAsync(int customerId, CustomerQuoteRequestDto request);

    /// <summary>
    /// Manual points correction (Stage 21, Step 4, <c>Admin</c> at the controller).
    /// Writes one ledger row and the new balance together.
    /// </summary>
    Task<LoyaltyAdjustmentDto> AdjustPointsAsync(
        int customerId, AdjustPointsDto dto, string actor);
}
