namespace ERP.Modules.CRM.DTOs;

// Shared by POST and PUT /api/crm/customers: create and update accept the same
// editable profile fields (Code and Status are server-owned). Phone is accepted
// in any common Ukrainian shape and normalized to +380XXXXXXXXX by the service.
public class SaveCustomerDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
}
