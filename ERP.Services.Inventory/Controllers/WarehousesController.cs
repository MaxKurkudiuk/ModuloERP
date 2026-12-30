using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Inventory.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Services.Inventory.Controllers;

/// <summary>
/// Stage 32 Крок 2: the extracted Inventory service serves the bare
/// <c>/api/warehouses</c> routes (the gateway rewrites <c>/api/v1/...</c> →
/// <c>/api/...</c> for the inventory cluster). Role gate mirrors the monolith
/// controller; the parity test in ERP.ArchitectureTests fails if they drift.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Manager")]
public class WarehousesController(
    IInventoryService inventory,
    IValidator<Warehouse> warehouseValidator,
    IValidator<UpdateWarehouseDto> updateValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IValidator<Warehouse> _warehouseValidator = warehouseValidator;
    private readonly IValidator<UpdateWarehouseDto> _updateValidator = updateValidator;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WarehouseDto>>> GetWarehouses()
        => Ok(await _inventory.GetWarehousesAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<WarehouseDto>> GetWarehouse(int id)
        => Ok(await _inventory.GetWarehouseAsync(id));

    [HttpPost]
    public async Task<ActionResult<WarehouseDto>> CreateWarehouse(WarehouseDto request)
    {
        var warehouse = new Warehouse
        {
            Name = request.Name.Trim(),
            Location = request.Location.Trim(),
        };

        var validation = await _warehouseValidator.ValidateAsync(warehouse);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var created = await _inventory.CreateWarehouseAsync(warehouse);
        return CreatedAtAction(nameof(GetWarehouse), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<WarehouseDto>> UpdateWarehouse(int id, UpdateWarehouseDto request)
    {
        var validation = await _updateValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        return Ok(await _inventory.UpdateWarehouseAsync(id, request));
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult> DeleteWarehouse(int id)
    {
        await _inventory.DeleteWarehouseAsync(id);
        return NoContent();
    }
}