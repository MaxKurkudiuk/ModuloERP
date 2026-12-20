namespace ERP.Modules.Finance.Enums;

/// <summary>
/// Known ПРРО (fiscal receipt registrars) providers (Stage 28). Stored as
/// string; adding a new provider later is a code change plus configuration.
/// </summary>
public enum FiscalProvider
{
    Checkbox,
    VchasnoCasa,
}
