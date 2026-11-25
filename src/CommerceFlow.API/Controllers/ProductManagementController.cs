using System.Security.Claims;
using CommerceFlow.API.Security;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;

[ApiController, Authorize(Policy = ManagementPolicies.Catalog), Route("api/v1/admin")]
public sealed class ProductManagementController(IManagement management) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpPost("categories")]
    public async Task<ActionResult<CatalogCategoryDto>> CreateCategory(CreateCategoryRequest request, CancellationToken ct)
    {
        var result = await management.CreateCategoryAsync(request, Actor, HttpContext.TraceIdentifier, ct);
        return Created("/api/v1/catalog/categories", result);
    }
    [HttpPost("products")]
    public async Task<ActionResult<ManagedProductDto>> Create(CreateProductRequest request, CancellationToken ct)
    {
        var result = await management.CreateProductAsync(request, Actor, HttpContext.TraceIdentifier, ct);
        return CreatedAtAction(nameof(Find), new { id = result.Id }, result);
    }
    [HttpGet("products/{id:guid}")]
    public Task<ManagedProductDto> Find(Guid id, CancellationToken ct) => management.ProductAsync(id, ct);
    [HttpPut("products/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, EditProductRequest request, CancellationToken ct)
    {
        await management.UpdateProductAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
    [HttpDelete("products/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromBody] VersionRequest request, CancellationToken ct)
    {
        await management.DeleteProductAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
    [HttpPut("products/{productId:guid}/variants/{variantId:guid}/price")]
    public async Task<IActionResult> Price(Guid productId, Guid variantId, PriceRequest request, CancellationToken ct)
    {
        await management.PriceAsync(productId, variantId, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpGet("categories/{id:guid}")]
    public Task<ManagedCategoryDto> Category(Guid id, CancellationToken ct) => management.CategoryAsync(id, ct);

    [HttpPut("categories/{id:guid}")]
    public async Task<IActionResult> RenameCategory(Guid id, EditCategoryRequest request, CancellationToken ct)
    {
        await management.RenameCategoryAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpDelete("categories/{id:guid}")]
    public async Task<IActionResult> DeleteCategory(Guid id, [FromBody] VersionRequest request, CancellationToken ct)
    {
        await management.DeleteCategoryAsync(id, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("products/{productId:guid}/variants")]
    public async Task<ActionResult<ManagedProductDto>> CreateVariant(Guid productId, CreateVariantRequest request, CancellationToken ct)
    {
        var result = await management.CreateVariantAsync(productId, request, Actor, HttpContext.TraceIdentifier, ct);
        return CreatedAtAction(nameof(Find), new { id = result.Id }, result);
    }

    [HttpDelete("products/{productId:guid}/variants/{variantId:guid}")]
    public async Task<IActionResult> DeleteVariant(Guid productId, Guid variantId, [FromBody] VersionRequest request, CancellationToken ct)
    {
        await management.DeleteVariantAsync(productId, variantId, request, Actor, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}


