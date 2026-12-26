using ERP.Core.DTOs;
using ERP.Core.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public class ItemsController(ICatalogService catalog, IValidator<CreateItemDto> itemValidator) : ControllerBase
{
    private readonly ICatalogService _catalog = catalog;
    private readonly IValidator<CreateItemDto> _itemValidator = itemValidator;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CatalogItemDto>>> GetItems()
        => Ok(await _catalog.GetItemsAsync());

    [HttpPost]
    public async Task<ActionResult<CatalogItemDto>> CreateItem(CreateItemDto request)
    {
        var validation = await _itemValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var created = await _catalog.CreateItemAsync(request);
        return CreatedAtAction(nameof(GetItems), created);
    }
}
