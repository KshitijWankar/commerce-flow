using System.ComponentModel.DataAnnotations;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CommerceFlow.Web.Controllers;

[Authorize(Roles=CommerceRoles.Administrator),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None),RequestSizeLimit(16384)]
public sealed class AdminManageController(AccountApi api,FinancialCommandSender financial,IConfiguration? configuration=null) : Controller
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if(configuration?["Commerce:ProcessingProfile"]=="Distributed")
        {
            var action=context.ActionDescriptor.RouteValues["action"];
            if(HttpMethods.IsGet(context.HttpContext.Request.Method)&&action is "Stock" or "Order")
            {context.ActionArguments.TryGetValue("id",out var id);context.Result=RedirectToAction(action,"DistributedAdmin",new{id});return;}
            if(action is "Receive" or "Adjust" or "Threshold" or "Fulfill" or "Cancel" or "RetryCancel")
            {context.Result=Conflict("Use the distributed operations page for this processing profile.");return;}
        }
        base.OnActionExecuting(context);
    }
    private async Task<HttpResponseMessage> Send(HttpMethod method,string path,object? body,CancellationToken ct)=>
        await api.SendAsync(method,"api/v1/"+path,body,await HttpContext.GetTokenAsync("access_token"),ct);
    private async Task<T> Read<T>(string path,CancellationToken ct)
    {
        using var response=await Send(HttpMethod.Get,path,null,ct);response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new HttpRequestException("Invalid administration response.");
    }
    private async Task<bool> Write(HttpMethod method,string path,object body,CancellationToken ct)
    {
        using var response=await Send(method,path,body,ct);
        if(response.IsSuccessStatusCode) return true;
        Response.StatusCode=(int)response.StatusCode;
        string? message=null;
        try { message=(await response.Content.ReadFromJsonAsync<ProblemDetails>(ct))?.Detail; } catch(System.Text.Json.JsonException) { }
        ModelState.AddModelError("",message is { Length: >0 and <=1000 } ? message :
            response.StatusCode==System.Net.HttpStatusCode.Conflict ? "The record changed or this action conflicts with its current state. Reload and review before retrying." :
            "The operation was not accepted. Review your input and permissions.");
        return false;
    }
    private IActionResult Failed(string action,object? values=null)
    { ViewData["Back"]=Url.Action(action,values); return View("CommandError"); }
    public override async Task OnActionExecutionAsync(ActionExecutingContext context,ActionExecutionDelegate next)
    {
        var result=await next();
        if(result.Exception is HttpRequestException or System.Text.Json.JsonException ||
            result.Exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            Response.StatusCode=result.Exception is HttpRequestException { StatusCode:System.Net.HttpStatusCode.NotFound } ? 404 : 503;
            ModelState.AddModelError("","The service could not complete the response. Review the current record before retrying; an earlier request may have committed.");
            ViewData["Back"]=Url.Action("Index","Admin");result.Result=View("CommandError");result.ExceptionHandled=true;
        }
    }
    private async Task CategoriesForForm(CancellationToken ct)=>ViewData["Categories"]=await Read<CatalogCategoryDto[]>("catalog/categories",ct);
    [HttpGet] public async Task<IActionResult> Products([Range(1,10000)] int page=1,CancellationToken ct=default)=>
        !ModelState.IsValid?BadRequest():View(await Read<AdminPageDto<AdminProductListDto>>("admin/reports/products?page="+page,ct));
    [HttpGet] public async Task<IActionResult> Categories([Range(1,10000)] int page=1,CancellationToken ct=default)=>
        !ModelState.IsValid?BadRequest():View(await Read<AdminPageDto<ManagedCategoryDto>>("admin/reports/categories?page="+page,ct));
    [HttpGet] public IActionResult CreateCategory()=>View(new CreateCategoryRequest("",""));
    [HttpPost] public async Task<IActionResult> CreateCategory(CreateCategoryRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return View(request);
        return await Write(HttpMethod.Post,"admin/categories",request,ct)?RedirectToAction(nameof(Categories)):View(request);
    }
    [HttpGet] public async Task<IActionResult> Category(Guid id,CancellationToken ct)=>View(await Read<ManagedCategoryDto>("admin/categories/"+id,ct));
    [HttpPost] public async Task<IActionResult> Category(Guid id,EditCategoryRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Category),new { id });
        return await Write(HttpMethod.Put,"admin/categories/"+id,request,ct)?RedirectToAction(nameof(Category),new { id }):Failed(nameof(Category),new { id });
    }
    [HttpPost] public async Task<IActionResult> DeleteCategory(Guid id,VersionRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Category),new { id });
        return await Write(HttpMethod.Delete,"admin/categories/"+id,request,ct)?RedirectToAction(nameof(Categories)):Failed(nameof(Category),new { id });
    }
    [HttpGet] public async Task<IActionResult> CreateProduct(CancellationToken ct)
    { await CategoriesForForm(ct);return View(new CreateProductRequest(Guid.Empty,"","","","",0,0)); }
    [HttpPost] public async Task<IActionResult> CreateProduct(CreateProductRequest request,CancellationToken ct)
    {
        if(ModelState.IsValid && await Write(HttpMethod.Post,"admin/products",request,ct)) return RedirectToAction(nameof(Products));
        await CategoriesForForm(ct);return View(request);
    }
    [HttpGet] public async Task<IActionResult> Product(Guid id,CancellationToken ct)
    { await CategoriesForForm(ct);return View(await Read<ManagedProductDto>("admin/products/"+id,ct)); }
    [HttpPost] public async Task<IActionResult> Product(Guid id,EditProductRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Product),new { id });
        return await Write(HttpMethod.Put,"admin/products/"+id,request,ct)?RedirectToAction(nameof(Product),new { id }):Failed(nameof(Product),new { id });
    }
    [HttpPost] public async Task<IActionResult> RetireProduct(Guid id,VersionRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Product),new { id });
        return await Write(HttpMethod.Delete,"admin/products/"+id,request,ct)?RedirectToAction(nameof(Product),new { id }):Failed(nameof(Product),new { id });
    }
    [HttpPost] public async Task<IActionResult> CreateVariant(Guid id,CreateVariantRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Product),new { id });
        return await Write(HttpMethod.Post,"admin/products/"+id+"/variants",request,ct)?RedirectToAction(nameof(Product),new { id }):Failed(nameof(Product),new { id });
    }
    [HttpPost] public async Task<IActionResult> EditVariant(Guid id,Guid variantId,EditVariantRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Product),new { id });
        return await Write(HttpMethod.Put,"admin/products/"+id+"/variants/"+variantId,request,ct)?RedirectToAction(nameof(Product),new { id }):Failed(nameof(Product),new { id });
    }
    [HttpPost] public async Task<IActionResult> RetireVariant(Guid id,Guid variantId,VersionRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Product),new { id });
        return await Write(HttpMethod.Delete,"admin/products/"+id+"/variants/"+variantId,request,ct)?RedirectToAction(nameof(Product),new { id }):Failed(nameof(Product),new { id });
    }
    [HttpGet] public async Task<IActionResult> Stock(Guid id,CancellationToken ct)=>View(await Read<ManagedInventoryDto>("admin/inventory/"+id,ct));
    [HttpPost] public async Task<IActionResult> Receive(Guid id,ReceiveStockRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Stock),new { id });
        return await Write(HttpMethod.Post,"admin/inventory/"+id+"/receipts",request,ct)?RedirectToAction(nameof(Stock),new { id }):Failed(nameof(Stock),new { id });
    }
    [HttpPost] public async Task<IActionResult> Adjust(Guid id,AdjustStockRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Stock),new { id });
        return await Write(HttpMethod.Post,"admin/inventory/"+id+"/adjustments",request,ct)?RedirectToAction(nameof(Stock),new { id }):Failed(nameof(Stock),new { id });
    }
    [HttpPost] public async Task<IActionResult> Threshold(Guid id,ThresholdRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Stock),new { id });
        return await Write(HttpMethod.Put,"admin/inventory/"+id+"/threshold",request,ct)?RedirectToAction(nameof(Stock),new { id }):Failed(nameof(Stock),new { id });
    }
    [HttpGet] public async Task<IActionResult> Order(Guid id,CancellationToken ct)=>View(await Read<OrderDto>("admin/orders/"+id,ct));
    [HttpPost] public async Task<IActionResult> Fulfill(Guid id,FulfillmentRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Order),new { id });
        return await Write(HttpMethod.Post,"admin/orders/"+id+"/fulfillment",request,ct)?RedirectToAction(nameof(Order),new { id }):Failed(nameof(Order),new { id });
    }
    [HttpPost] public async Task<IActionResult> Cancel(Guid id,OrderActionRequest request,bool refund,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Order),new { id });
        var result=await financial.SendAsync("api/v1/admin/orders/"+id+(refund?"/refund":"/cancel"),request,
            await HttpContext.GetTokenAsync("access_token"),id,ct);
        if(result.Completed) return RedirectToAction(nameof(Order),new { id });
        Response.StatusCode=result.Status;
        return View("FinancialRetry",new CommerceFlow.Web.Models.FinancialRetryModel(id,nameof(Cancel),request.IdempotencyKey,
            null,false,refund,request.Reason,result.Message));
    }
    [HttpGet] public async Task<IActionResult> Customer(Guid id,CancellationToken ct)=>View(await Read<CustomerDetailDto>("admin/customers/"+id,ct));
    [HttpPost] public async Task<IActionResult> Customer(Guid id,CustomerStateRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return Failed(nameof(Customer),new { id });
        return await Write(HttpMethod.Put,"admin/customers/"+id+"/state",request,ct)?RedirectToAction(nameof(Customer),new { id }):Failed(nameof(Customer),new { id });
    }
    [HttpGet] public async Task<IActionResult> Activity(Guid id,[Range(1,10000)] int page=1,CancellationToken ct=default)=>
        !ModelState.IsValid?BadRequest():View("~/Views/Admin/Audit.cshtml",await Read<AdminPageDto<AdminAuditDto>>("admin/reports/resources/"+id+"/audit?page="+page,ct));
}

