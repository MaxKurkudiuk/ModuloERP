using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Read-only loyalty tier catalog (Stage 21, Step 4). Open to every authenticated
/// user because the Sales order form shows the customer's tier and base discount.
/// </summary>
[ApiController]
[Route("api/v1/crm/loyalty")]
[Authorize]
public class LoyaltyController : ControllerBase
{
    [HttpGet("tiers")]
    public ActionResult<IReadOnlyList<LoyaltyTierDto>> GetTiers() =>
        Ok(LoyaltyTierCatalog.All.Select(t => new LoyaltyTierDto
        {
            Tier = t.Tier,
            Name = t.Name,
            MinLifetimeValue = t.MinLifetimeValue,
            DiscountPercent = t.DiscountPercent,
        }).ToList());
}
