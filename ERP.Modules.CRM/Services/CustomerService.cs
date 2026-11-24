using ERP.Core.Contracts;
using ERP.Core.Exceptions;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Customer base and interaction history (Stage 21, Step 2).
/// <para>
/// Phone is stored normalized (+380XXXXXXXXX) and email lower-cased, so the
/// filtered unique indexes on <c>Customers</c> are the real duplicate guard:
/// the pre-check gives a clean message, and a Postgres 23505 race is translated
/// to the same 409 instead of a 500.
/// </para>
/// </summary>
public class CustomerService(
    CrmDbContext crmDb,
    ICustomerDirectory customerDirectory,
    ILoyaltyService loyalty) : ICustomerService
{
    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ICustomerDirectory _customerDirectory = customerDirectory;
    private readonly ILoyaltyService _loyalty = loyalty;

    public async Task<PagedResult<CustomerListDto>> GetCustomersAsync(CustomerQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _crmDb.Customers.AsNoTracking();

        if (query.Status.HasValue)
        {
            var status = query.Status.Value;
            filtered = filtered.Where(c => c.Status == status);
        }

        if (query.RfmSegment.HasValue)
        {
            var segment = query.RfmSegment.Value;
            filtered = filtered.Where(c => c.RfmSegment == segment);
        }

        if (query.Tier.HasValue)
        {
            var tier = query.Tier.Value;
            filtered = filtered.Where(c => c.LoyaltyAccount != null && c.LoyaltyAccount.Tier == tier);
        }

        if (!string.IsNullOrWhiteSpace(query.Query))
        {
            var term = query.Query.Trim();
            var pattern = $"%{term}%";
            // Phone is stored normalized, so a typed "067..." only matches when
            // the term itself is a valid number; everything else goes through ILike.
            var phone = PhoneNormalizer.TryNormalize(term, out var normalizedPhone) ? normalizedPhone : null;

            filtered = filtered.Where(c =>
                EF.Functions.ILike(c.Name, pattern) ||
                EF.Functions.ILike(c.Code, pattern) ||
                (c.Email != null && EF.Functions.ILike(c.Email, pattern)) ||
                (phone != null && c.Phone == phone));
        }

        var total = await filtered.CountAsync();

        var ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "ltv" => query.Desc
                ? filtered.OrderByDescending(c => c.TotalSpent).ThenBy(c => c.Id)
                : filtered.OrderBy(c => c.TotalSpent).ThenBy(c => c.Id),
            "lastorder" => query.Desc
                ? filtered.OrderByDescending(c => c.LastOrderAt).ThenBy(c => c.Id)
                : filtered.OrderBy(c => c.LastOrderAt).ThenBy(c => c.Id),
            "created" => query.Desc
                ? filtered.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id)
                : filtered.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id),
            _ => query.Desc
                ? filtered.OrderByDescending(c => c.Name).ThenBy(c => c.Id)
                : filtered.OrderBy(c => c.Name).ThenBy(c => c.Id),
        };

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CustomerListDto
            {
                Id = c.Id,
                Code = c.Code,
                Name = c.Name,
                Phone = c.Phone,
                Email = c.Email,
                Status = c.Status,
                Tier = c.LoyaltyAccount != null ? c.LoyaltyAccount.Tier : LoyaltyTier.Bronze,
                RfmSegment = c.RfmSegment,
                OrdersCount = c.OrdersCount,
                TotalSpent = c.TotalSpent,
                LastOrderAt = c.LastOrderAt,
                CreatedAt = c.CreatedAt,
            })
            .ToListAsync();

        return new PagedResult<CustomerListDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<CustomerDetailsDto?> GetCustomerAsync(int id)
    {
        var customer = await _crmDb.Customers
            .AsNoTracking()
            .Include(c => c.LoyaltyAccount)
            .FirstOrDefaultAsync(c => c.Id == id);

        return customer is null ? null : ToDetailsDto(customer);
    }

    public async Task<CustomerDetailsDto> CreateCustomerAsync(SaveCustomerDto dto)
    {
        var phone = PhoneNormalizer.Normalize(dto.Phone);
        var email = NormalizeEmail(dto.Email);

        await EnsureUniqueAsync(phone, email, excludeId: null);

        var now = DateTime.UtcNow;
        var customer = new Customer
        {
            Name = dto.Name.Trim(),
            Phone = phone,
            Email = email,
            Address = Clean(dto.Address),
            Notes = Clean(dto.Notes),
            Status = CustomerStatus.Active,
            RfmScore = "111",
            RfmSegment = RfmSegment.New,
            CreatedAt = now,
            UpdatedAt = now,
            // One loyalty account per customer from day one, so every later
            // points operation has a row to update (Step 4).
            LoyaltyAccount = new LoyaltyAccount
            {
                PointsBalance = 0,
                Tier = LoyaltyTier.Bronze,
                UpdatedAt = now,
            },
        };

        _crmDb.Customers.Add(customer);
        await SaveWithDuplicateGuardAsync();

        return ToDetailsDto(customer);
    }

    public async Task<CustomerDetailsDto> UpdateCustomerAsync(int id, SaveCustomerDto dto)
    {
        var customer = await _crmDb.Customers
            .Include(c => c.LoyaltyAccount)
            .FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new KeyNotFoundException($"Клієнта з Id={id} не знайдено.");

        var phone = PhoneNormalizer.Normalize(dto.Phone);
        var email = NormalizeEmail(dto.Email);

        await EnsureUniqueAsync(phone, email, excludeId: id);

        customer.Name = dto.Name.Trim();
        customer.Phone = phone;
        customer.Email = email;
        customer.Address = Clean(dto.Address);
        customer.Notes = Clean(dto.Notes);
        customer.UpdatedAt = DateTime.UtcNow;

        await SaveWithDuplicateGuardAsync();

        return ToDetailsDto(customer);
    }

    public async Task<CustomerDetailsDto> UpdateStatusAsync(int id, CustomerStatus status)
    {
        var customer = await _crmDb.Customers
            .Include(c => c.LoyaltyAccount)
            .FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new KeyNotFoundException($"Клієнта з Id={id} не знайдено.");

        // Blocked/Inactive never deletes history; ordering is blocked in
        // CustomerDirectory (Step 4).
        customer.Status = status;
        customer.UpdatedAt = DateTime.UtcNow;

        await _crmDb.SaveChangesAsync();

        return ToDetailsDto(customer);
    }

    public async Task<IReadOnlyList<InteractionDto>> GetInteractionsAsync(int customerId)
    {
        await EnsureExistsAsync(customerId);

        return await _crmDb.CustomerInteractions
            .AsNoTracking()
            .Where(i => i.CustomerId == customerId)
            .OrderByDescending(i => i.OccurredAt)
            .ThenByDescending(i => i.Id)
            .Select(i => new InteractionDto
            {
                Id = i.Id,
                CustomerId = i.CustomerId,
                Type = i.Type,
                Subject = i.Subject,
                Notes = i.Notes,
                OccurredAt = i.OccurredAt,
                CreatedBy = i.CreatedBy,
                CreatedAt = i.CreatedAt,
            })
            .ToListAsync();
    }

    public async Task<InteractionDto> AddInteractionAsync(
        int customerId, CreateInteractionDto dto, string createdBy)
    {
        await EnsureExistsAsync(customerId);

        var now = DateTime.UtcNow;
        var interaction = new CustomerInteraction
        {
            CustomerId = customerId,
            Type = dto.Type,
            Subject = dto.Subject.Trim(),
            Notes = Clean(dto.Notes),
            OccurredAt = EnsureUtc(dto.OccurredAt ?? now),
            CreatedBy = NormalizeActor(createdBy),
            CreatedAt = now,
        };

        _crmDb.CustomerInteractions.Add(interaction);
        await _crmDb.SaveChangesAsync();

        return new InteractionDto
        {
            Id = interaction.Id,
            CustomerId = interaction.CustomerId,
            Type = interaction.Type,
            Subject = interaction.Subject,
            Notes = interaction.Notes,
            OccurredAt = interaction.OccurredAt,
            CreatedBy = interaction.CreatedBy,
            CreatedAt = interaction.CreatedAt,
        };
    }

    public async Task<LoyaltyLedgerDto?> GetLoyaltyAsync(int customerId)
    {
        var customer = await _crmDb.Customers
            .AsNoTracking()
            .Include(c => c.LoyaltyAccount)
            .FirstOrDefaultAsync(c => c.Id == customerId);

        if (customer is null)
        {
            return null;
        }

        var transactions = await _crmDb.LoyaltyTransactions
            .AsNoTracking()
            .Where(t => t.CustomerId == customerId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Select(t => new LoyaltyTransactionDto
            {
                Id = t.Id,
                OrderId = t.OrderId,
                Type = t.Type,
                Points = t.Points,
                Reason = t.Reason,
                CreatedAt = t.CreatedAt,
            })
            .ToListAsync();

        var account = customer.LoyaltyAccount;

        return new LoyaltyLedgerDto
        {
            CustomerId = customer.Id,
            PointsBalance = account?.PointsBalance ?? 0,
            Tier = account?.Tier ?? LoyaltyTier.Bronze,
            TotalEarned = account?.TotalEarned ?? 0,
            TotalRedeemed = account?.TotalRedeemed ?? 0,
            Transactions = transactions,
        };
    }

    public async Task<CustomerQuoteDto> GetQuoteAsync(
        int customerId, CustomerQuoteRequestDto request)
    {
        var quote = await _customerDirectory.GetForOrderAsync(
            customerId, request.Subtotal, request.RedeemPoints);

        return new CustomerQuoteDto
        {
            CustomerId = quote.CustomerId,
            CustomerName = quote.CustomerName,
            CustomerPhone = quote.CustomerPhone,
            LoyaltyTier = quote.LoyaltyTier,
            LoyaltyTierName = TierName(quote.LoyaltyTier),
            Subtotal = quote.Subtotal,
            DiscountRuleId = quote.DiscountRuleId,
            DiscountRuleName = quote.DiscountRuleName,
            DiscountPercent = quote.DiscountPercent,
            DiscountAmount = quote.DiscountAmount,
            PointsRedeemed = quote.PointsRedeemed,
            PointsDiscountAmount = quote.PointsDiscountAmount,
            MaxRedeemablePoints = quote.MaxRedeemablePoints,
            TotalAmount = quote.TotalAmount,
        };
    }

    private static string TierName(string tierKey) =>
        Enum.TryParse<LoyaltyTier>(tierKey, out var tier)
            ? LoyaltyTierCatalog.UkrainianName(tier)
            : tierKey;

    public Task<LoyaltyAdjustmentDto> AdjustPointsAsync(
        int customerId, AdjustPointsDto dto, string actor) =>
        _loyalty.AdjustAsync(customerId, dto.Points, dto.Reason, actor);

    private async Task EnsureUniqueAsync(string phone, string? email, int? excludeId)
    {
        // excludeId is only ever a real id, so `?? 0` keeps the comparison
        // translatable (comparing against NULL would filter out every row).
        var excluded = excludeId ?? 0;

        if (await _crmDb.Customers.AnyAsync(c => c.Phone == phone && c.Id != excluded))
        {
            throw new DuplicateResourceException("Клієнт з таким номером телефону вже існує.");
        }

        if (email is not null && await _crmDb.Customers.AnyAsync(c => c.Email == email && c.Id != excluded))
        {
            throw new DuplicateResourceException("Клієнт з такою електронною поштою вже існує.");
        }
    }

    private async Task EnsureExistsAsync(int customerId)
    {
        var exists = await _crmDb.Customers.AnyAsync(c => c.Id == customerId);
        if (!exists)
        {
            throw new KeyNotFoundException($"Клієнта з Id={customerId} не знайдено.");
        }
    }

    private async Task SaveWithDuplicateGuardAsync()
    {
        try
        {
            await _crmDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two concurrent creates passed the pre-check; the unique index is
            // the backstop. Same client-visible outcome as the pre-check.
            throw new DuplicateResourceException(
                "Клієнт з таким телефоном або електронною поштою вже існує.");
        }
    }

    private static CustomerDetailsDto ToDetailsDto(Customer customer) => new()
    {
        Id = customer.Id,
        Code = customer.Code,
        Name = customer.Name,
        Phone = customer.Phone,
        Email = customer.Email,
        Address = customer.Address,
        Notes = customer.Notes,
        Status = customer.Status,
        OrdersCount = customer.OrdersCount,
        TotalSpent = customer.TotalSpent,
        PipelineAmount = customer.PipelineAmount,
        FirstOrderAt = customer.FirstOrderAt,
        LastOrderAt = customer.LastOrderAt,
        RfmScore = customer.RfmScore,
        RfmSegment = customer.RfmSegment,
        CreatedAt = customer.CreatedAt,
        UpdatedAt = customer.UpdatedAt,
        Loyalty = customer.LoyaltyAccount is null
            ? null
            : new LoyaltyAccountDto
            {
                PointsBalance = customer.LoyaltyAccount.PointsBalance,
                Tier = customer.LoyaltyAccount.Tier,
                TotalEarned = customer.LoyaltyAccount.TotalEarned,
                TotalRedeemed = customer.LoyaltyAccount.TotalRedeemed,
                UpdatedAt = customer.LoyaltyAccount.UpdatedAt,
            },
    };

    private static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeActor(string? createdBy) =>
        string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim();

    // Npgsql rejects Unspecified-Kind parameters against timestamptz columns
    // (HTTP 500); normalize so any client date shape is safe to store.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
