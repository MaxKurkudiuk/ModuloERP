using ERP.Core.DTOs;
using ERP.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ItemsController(ICatalogService catalog) : ControllerBase
{
    private readonly ICatalogService _catalog = catalog;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CatalogItemDto>>> GetItems()
        => Ok(await _catalog.GetItemsAsync());
}
