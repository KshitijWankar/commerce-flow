using System.Diagnostics;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Web.Models;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.Web.Controllers;
public class HomeController(CatalogClient catalog) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var query = new CatalogSearchRequest { PageSize = 4 };
        try { return View(new StoreModel(query, await catalog.GetAsync<CatalogPageDto>(CatalogClient.Query(query), ct), [])); }
        catch (CatalogUnavailableException) { return View(new StoreModel(query, null, [], true)); }
    }
    public IActionResult Privacy() => View();
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}

