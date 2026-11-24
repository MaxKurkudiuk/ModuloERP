using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Loyalty ledger (Stage 21, Step 4). Every balance change is written together
/// with its ledger row in one <c>SaveChanges</c>; the balance is never updated
/// without a matching transaction.
/// <para>
/// <see cref="LoyaltyAccount"/> uses PostgreSQL <c>xmin</c> as an optimistic
/// concurrency token, so two simultaneous adjustments cannot silently overwrite
/// each other. A conflict reloads the account and re-applies the same delta,
/// up to three attempts.
/// </para>
/// </summary>
public class LoyaltyService(CrmDbContext crmDb, ILogger<LoyaltyService> logger) : ILoyaltyService
{
    private const int MaxAttempts = 3;

    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ILogger<LoyaltyService> _logger = logger;

    public async Task<LoyaltyAdjustmentDto> AdjustAsync(
        int customerId,
        int points,
        string reason,
        string actor)
    {
        if (points == 0)
        {
            throw new InvalidOperationException("Сума коригування не може дорівнювати нулю.");
        }

        var exists = await _crmDb.Customers.AnyAsync(c => c.Id == customerId);
        if (!exists)
        {
            throw new KeyNotFoundException($"Клієнта з Id={customerId} не знайдено.");
        }

        for (var attempt = 1; ; attempt++)
        {
            var account = await _crmDb.LoyaltyAccounts
                .FirstOrDefaultAsync(a => a.CustomerId == customerId);

            var now = DateTime.UtcNow;

            if (account is null)
            {
                // Legacy rows normally get an account from the data migration or
                // CustomerService.CreateCustomerAsync; this is the safety net.
                account = new LoyaltyAccount
                {
                    CustomerId = customerId,
                    PointsBalance = 0,
                    Tier = LoyaltyTier.Bronze,
                    UpdatedAt = now,
                };
                _crmDb.LoyaltyAccounts.Add(account);
            }

            var newBalance = account.PointsBalance + points;
            if (newBalance < 0)
            {
                throw new InvalidOperationException(
                    $"Недостатньо балів: на балансі {account.PointsBalance}, " +
                    $"списано {Math.Abs(points)}.");
            }

            account.PointsBalance = newBalance;

            if (points > 0)
            {
                account.TotalEarned += points;
            }
            else
            {
                account.TotalRedeemed += -points;
            }

            account.UpdatedAt = now;

            var transaction = new LoyaltyTransaction
            {
                CustomerId = customerId,
                Type = LoyaltyTransactionType.Adjust,
                // Manual adjustments are the one place direction cannot be
                // derived from the type, so the sign lives on Points.
                Points = points,
                Reason = BuildReason(reason, actor),
                CreatedAt = now,
            };

            _crmDb.LoyaltyTransactions.Add(transaction);

            try
            {
                await _crmDb.SaveChangesAsync();

                return new LoyaltyAdjustmentDto
                {
                    CustomerId = customerId,
                    AppliedPoints = points,
                    PointsBalance = account.PointsBalance,
                    TotalEarned = account.TotalEarned,
                    TotalRedeemed = account.TotalRedeemed,
                };
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                _logger.LogWarning(
                    "Concurrency conflict adjusting points for customer {CustomerId} " +
                    "(attempt {Attempt} of {MaxAttempts}); reloading and retrying.",
                    customerId, attempt, MaxAttempts);

                // Drop the pending ledger row (it is re-created above) and pull
                // the fresh balance, then apply the same delta again.
                _crmDb.LoyaltyTransactions.Remove(transaction);

                var entry = _crmDb.Entry(account);
                if (entry.State != EntityState.Detached)
                {
                    await entry.ReloadAsync();
                }
            }
        }
    }

    private static string BuildReason(string reason, string actor)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? "Коригування" : reason.Trim();
        var by = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();
        var full = $"{text} ({by})";

        return full.Length <= 500 ? full : full[..500];
    }
}
