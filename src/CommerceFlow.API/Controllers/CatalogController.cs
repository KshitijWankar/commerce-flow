using CommerceFlow.Application.Catalog;
using CommerceFlow.Contracts.Catalog;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;

[ApiController]
[Route("api/v1/catalog")]
public sealed class CatalogController(ICatalogQueries queries) : ControllerBase
{
    [HttpGet("products")]
    public Task<CatalogPageDto> Search([FromQuery] CatalogSearchRequest request, CancellationToken cancellationToken) =>
        queries.SearchAsync(request, cancellationToken);

    [HttpGet("products/{id:guid}")]
    public async Task<ActionResult<CatalogProductDetailsDto>> Find(Guid id, CancellationToken cancellationToken)
    {
        var product = await queries.FindAsync(id, cancellationToken);
        return product is null ? NotFound() : Ok(product);
    }

    [HttpGet("categories")]
    public Task<IReadOnlyList<CatalogCategoryDto>> Categories(CancellationToken cancellationToken) =>
        queries.CategoriesAsync(cancellationToken);
}

