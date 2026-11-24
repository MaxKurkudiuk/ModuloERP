using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Loyalty ledger (Stage 21). Every balance change is written together with its
/// ledger row in one <c>SaveChanges</c>; the balance is never updated without a
/// matching transaction.
/// <para>
/// <see cref="LoyaltyAccount"/> uses PostgreSQL <c>xmin</c> as an optimistic
/// concurrency token, so two simultaneous adjustments cannot silently overwrite
/// each other. A conflict reloads the account and re-applies the same delta,
/// up to three attempts.
/// </para>
/// <para>
/// Order-driven entries (<c>Earn</c>/<c>Redeem</c>/<c>ReverseEarn</c>/
/// <c>RestoreRedeem</c>) are idempotent per <c>(OrderId, Type)</c>: the ledger is
/// checked first, so a replayed post-commit event is a no-op.
/// </para>
/// </summary>
public class LoyaltyService(
    CrmDbContext crmDb,
    IOptions<CrmOptions> options,
    ILogger<LoyaltyService> logger) : ILoyaltyService
{
    private const int MaxAttempts = 3;

    private readonly CrmDbContext _crmDb = crmDb;
    private readonly CrmOptions _options = options.Value;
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

    public Task<int> RedeemForOrderAsync(
        int customerId, int orderId, int requestedPoints,
        CancellationToken cancellationToken = default)
    {
        if (requestedPoints <= 0)
        {
            return Task.FromResult(0);
        }

        return ApplyOrderEntryAsync(
            customerId, orderId, LoyaltyTransactionType.Redeem,
            requestedPoints, "Списання балів за замовлення",
            credit: false, cancellationToken);
    }

    public async Task<int> RestoreRedeemForOrderAsync(
        int customerId, int orderId, CancellationToken cancellationToken = default)
    {
        var redeemed = await GetOrderEntryAmountAsync(
            orderId, LoyaltyTransactionType.Redeem, cancellationToken);

        if (redeemed <= 0)
        {
            // Nothing was ever reserved; still report a replay's restore amount.
            return await GetOrderEntryAmountAsync(
                orderId, LoyaltyTransactionType.RestoreRedeem, cancellationToken);
        }

        return await ApplyOrderEntryAsync(
            customerId, orderId, LoyaltyTransactionType.RestoreRedeem,
            redeemed, "Повернення балів за скасоване замовлення",
            credit: true, cancellationToken);
    }

    public Task<int> EarnForOrderAsync(
        int customerId, int orderId, decimal totalAmount,
        CancellationToken cancellationToken = default)
    {
        var points = LoyaltyMath.EarnedPoints(totalAmount, _options.PointsPerHundred);

        if (points <= 0)
        {
            return Task.FromResult(0);
        }

        return ApplyOrderEntryAsync(
            customerId, orderId, LoyaltyTransactionType.Earn,
            points, "Нарахування балів за замовлення",
            credit: true, cancellationToken);
    }

    public async Task<int> ReverseEarnForOrderAsync(
        int customerId, int orderId, CancellationToken cancellationToken = default)
    {
        var earned = await GetOrderEntryAmountAsync(
            orderId, LoyaltyTransactionType.Earn, cancellationToken);

        if (earned <= 0)
        {
            return await GetOrderEntryAmountAsync(
                orderId, LoyaltyTransactionType.ReverseEarn, cancellationToken);
        }

        return await ApplyOrderEntryAsync(
            customerId, orderId, LoyaltyTransactionType.ReverseEarn,
            earned, "Скасування нарахованих балів",
            credit: false, cancellationToken);
    }

    /// <summary>
    /// Writes one order-driven ledger entry and updates the balance/counters.
    /// Credits always apply in full; debits are clamped to the current balance
    /// (a zero result writes nothing, so a later replay can retry). Idempotent
    /// per <c>(OrderId, Type)</c>.
    /// </summary>
    private async Task<int> ApplyOrderEntryAsync(
        int customerId,
        int orderId,
        LoyaltyTransactionType type,
        int requestedPoints,
        string reason,
        bool credit,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var existing = await GetOrderEntryAmountAsync(orderId, type, cancellationToken);
            if (existing > 0 || await OrderEntryExistsAsync(orderId, type, cancellationToken))
            {
                return existing;
            }

            var account = await GetOrCreateAccountAsync(customerId, cancellationToken);
            var now = DateTime.UtcNow;

            var applied = credit
                ? requestedPoints
                : Math.Min(requestedPoints, account.PointsBalance);

            if (applied <= 0)
            {
                _logger.LogWarning(
                    "Cannot {Type} {Points} point(s) for order {OrderId}: " +
                    "customer {CustomerId} balance is {Balance}.",
                    type, requestedPoints, orderId, customerId, account.PointsBalance);
                return 0;
            }

            account.PointsBalance += credit ? applied : -applied;

            switch (type)
            {
                case LoyaltyTransactionType.Earn:
                    account.TotalEarned += applied;
                    break;
                case LoyaltyTransactionType.ReverseEarn:
                    account.TotalEarned = Math.Max(0, account.TotalEarned - applied);
                    break;
                case LoyaltyTransactionType.Redeem:
                    account.TotalRedeemed += applied;
                    break;
                case LoyaltyTransactionType.RestoreRedeem:
                    account.TotalRedeemed = Math.Max(0, account.TotalRedeemed - applied);
                    break;
            }

            account.UpdatedAt = now;

            var transaction = new LoyaltyTransaction
            {
                CustomerId = customerId,
                OrderId = orderId,
                Type = type,
                Points = applied,
                Reason = reason,
                CreatedAt = now,
            };

            _crmDb.LoyaltyTransactions.Add(transaction);

            try
            {
                await _crmDb.SaveChangesAsync(cancellationToken);
                return applied;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                _logger.LogWarning(
                    "Concurrency conflict writing {Type} for order {OrderId} " +
                    "(attempt {Attempt} of {MaxAttempts}); retrying.",
                    type, orderId, attempt, MaxAttempts);

                _crmDb.LoyaltyTransactions.Remove(transaction);
                var entry = _crmDb.Entry(account);
                if (entry.State != EntityState.Detached)
                {
                    entry.State = EntityState.Detached;
                }
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent duplicate of the same event inserted the row
                // first; that write already moved the balance, so just report it.
                _crmDb.Entry(transaction).State = EntityState.Detached;

                var winner = await _crmDb.LoyaltyTransactions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        t => t.OrderId == orderId && t.Type == type, cancellationToken);

                _logger.LogInformation(
                    "Ledger entry {Type} for order {OrderId} was written concurrently; skipping.",
                    type, orderId);

                return winner?.Points ?? 0;
            }
        }
    }

    private async Task<LoyaltyAccount> GetOrCreateAccountAsync(
        int customerId, CancellationToken cancellationToken)
    {
        var account = await _crmDb.LoyaltyAccounts
            .FirstOrDefaultAsync(a => a.CustomerId == customerId, cancellationToken);

        if (account is not null)
        {
            return account;
        }

        // Safety net for a customer inserted outside the API; normally the
        // account exists from CreateCustomerAsync or the data migration.
        account = new LoyaltyAccount
        {
            CustomerId = customerId,
            PointsBalance = 0,
            Tier = LoyaltyTier.Bronze,
            UpdatedAt = DateTime.UtcNow,
        };

        _crmDb.LoyaltyAccounts.Add(account);
        return account;
    }

    private Task<bool> OrderEntryExistsAsync(
        int orderId, LoyaltyTransactionType type, CancellationToken cancellationToken) =>
        _crmDb.LoyaltyTransactions
            .AsNoTracking()
            .AnyAsync(t => t.OrderId == orderId && t.Type == type, cancellationToken);

    private async Task<int> GetOrderEntryAmountAsync(
        int orderId, LoyaltyTransactionType type, CancellationToken cancellationToken) =>
        await _crmDb.LoyaltyTransactions
            .AsNoTracking()
            .Where(t => t.OrderId == orderId && t.Type == type)
            .Select(t => t.Points)
            .FirstOrDefaultAsync(cancellationToken);

    private static string BuildReason(string reason, string actor)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? "Коригування" : reason.Trim();
        var by = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();
        var full = $"{text} ({by})";

        return full.Length <= 500 ? full : full[..500];
    }
}
