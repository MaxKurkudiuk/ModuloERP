using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Supplier directory and price lists (Stage 20). Purchasing is an
/// Admin/Manager capability: WarehouseWorker gets 403.
/// </summary>
[ApiController]
[Route("api/v1/purchasing/suppliers")]
[Authorize(Roles = "Admin,Manager")]
public class SuppliersController(
    ISupplierService suppliers,
    IValidator<SaveSupplierDto> saveValidator,
    IValidator<UpsertSupplierItemDto> itemValidator) : ControllerBase
{
    private readonly ISupplierService _suppliers = suppliers;
    private readonly IValidator<SaveSupplierDto> _saveValidator = saveValidator;
    private readonly IValidator<UpsertSupplierItemDto> _itemValidator = itemValidator;

    // Parameter is named `filter`, not `query`: a parameter named `query` collides
    // with this DTO's `Query` query-string key and MVC then binds a default
    // instance instead (paging/active/search all silently ignored).
    [HttpGet]
    public async Task<ActionResult<PagedResult<SupplierDto>>> GetSuppliers(
        [FromQuery] SupplierQuery filter)
        => Ok(await _suppliers.GetSuppliersAsync(filter));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<SupplierDetailsDto>> GetSupplier(int id)
    {
        var supplier = await _suppliers.GetSupplierAsync(id);
        if (supplier is null)
        {
            return NotFound();
        }

        return Ok(supplier);
    }

    [HttpPost]
    public async Task<ActionResult<SupplierDto>> CreateSupplier([FromBody] SaveSupplierDto request)
    {
        var validation = await _saveValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var created = await _suppliers.CreateSupplierAsync(request);
        return CreatedAtAction(nameof(GetSupplier), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<SupplierDto>> UpdateSupplier(int id, [FromBody] SaveSupplierDto request)
    {
        var validation = await _saveValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        return Ok(await _suppliers.UpdateSupplierAsync(id, request));
    }

    // Soft delete: suppliers are deactivated, never removed, so purchase history
    // and order snapshots stay intact.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteSupplier(int id)
    {
        await _suppliers.DeactivateSupplierAsync(id);
        return NoContent();
    }

    [HttpGet("{id:int}/items")]
    public async Task<ActionResult<IReadOnlyList<SupplierItemDto>>> GetSupplierItems(int id)
        => Ok(await _suppliers.GetSupplierItemsAsync(id));

    [HttpPut("{id:int}/items/{itemId:int}")]
    public async Task<ActionResult<SupplierItemDto>> UpsertSupplierItem(
        int id, int itemId, [FromBody] UpsertSupplierItemDto request)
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

        return Ok(await _suppliers.UpsertSupplierItemAsync(id, itemId, request));
    }

    [HttpDelete("{id:int}/items/{itemId:int}")]
    public async Task<IActionResult> DeleteSupplierItem(int id, int itemId)
    {
        await _suppliers.DeactivateSupplierItemAsync(id, itemId);
        return NoContent();
    }
}
