using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// PATCH /api/crm/customers/{id}/status. Enums travel as numbers (no global
// string-enum converter in this API).
public class UpdateCustomerStatusDto
{
    public CustomerStatus Status { get; set; }
}
