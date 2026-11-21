namespace ERP.Modules.CRM.Enums;

/// <summary>
/// Append-only loyalty ledger entry kind. Points are always stored positive;
/// the type determines whether they add to or subtract from the balance.
/// </summary>
public enum LoyaltyTransactionType
{
    Earn,           // Нараховано за оплачене замовлення
    Redeem,         // Списано при оформленні замовлення
    ReverseEarn,    // Скасовано раніше нараховані бали
    RestoreRedeem,  // Повернено списані бали
    Adjust,         // Ручне коригування адміністратором
    Backfill        // Міграційне нарахування для легасі-замовлень
}
