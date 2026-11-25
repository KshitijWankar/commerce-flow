using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Web.Models;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.Web.Controllers;
public sealed class CatalogController(CatalogClient catalog) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] CatalogSearchRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) { Response.StatusCode = 400; return View(new StoreModel(new(), null, [])); }
        try
        {
            var products = await catalog.GetAsync<CatalogPageDto>(CatalogClient.Query(request), ct);
            var categories = await catalog.GetAsync<CatalogCategoryDto[]>("api/v1/catalog/categories", ct) ?? [];
            return View(new StoreModel(request, products, categories));
        }
        catch (CatalogUnavailableException) { Response.StatusCode = 503; return View(new StoreModel(request, null, [], true)); }
    }
    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        try
        {
            var product = await catalog.GetAsync<CatalogProductDetailsDto>("api/v1/catalog/products/" + id, ct);
            if (product is null) { Response.StatusCode = 404; return View("Unavailable", "This product is no longer available."); }
            return View(product);
        }
        catch (CatalogUnavailableException) { Response.StatusCode = 503; return View("Unavailable", "The store is temporarily unavailable. Please try again shortly."); }
    }
}

