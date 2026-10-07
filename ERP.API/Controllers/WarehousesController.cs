using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Inventory.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Manager")]
public class WarehousesController(
    IInventoryService inventory,
    IValidator<Warehouse> warehouseValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IValidator<Warehouse> _warehouseValidator = warehouseValidator;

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
}
