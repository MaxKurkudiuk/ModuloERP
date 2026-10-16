using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AnalyticsController(IAnalyticsService analytics) : ControllerBase
{
    private readonly IAnalyticsService _analytics = analytics;

    [HttpGet("summary")]
    public async Task<ActionResult<AnalyticsSummaryDto>> GetSummary()
        => Ok(await _analytics.GetSummaryAsync());
}
