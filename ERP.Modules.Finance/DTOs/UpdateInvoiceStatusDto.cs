namespace ERP.Modules.Finance.DTOs;

public class UpdateInvoiceStatusDto
{
    public string Status { get; set; } = string.Empty; // Paid | Void
}
