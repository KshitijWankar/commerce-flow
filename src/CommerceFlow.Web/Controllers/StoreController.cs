using System.ComponentModel.DataAnnotations;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CommerceFlow.Web.Controllers;

[Authorize(Roles=CommerceRoles.Customer), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class StoreController(AccountApi api,FinancialCommandSender financial,IConfiguration? configuration=null) : Controller
{
    private async Task<HttpResponseMessage> Send(HttpMethod method,string path,object? body,CancellationToken ct) =>
        await api.SendAsync(method,path,body,await HttpContext.GetTokenAsync("access_token"),ct);
    private async Task<T> Read<T>(string path,CancellationToken ct)
    {
        using var response=await Send(HttpMethod.Get,path,null,ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new HttpRequestException("Invalid store response.");
    }
    private async Task<bool> Write(HttpMethod method,string path,object body,CancellationToken ct)
    {
        using var response=await Send(method,path,body,ct);
        if(response.IsSuccessStatusCode) return true;
        TempData["StoreNotice"]=response.StatusCode==System.Net.HttpStatusCode.Conflict
            ? "The cart, stock or order changed. Review the latest information before retrying."
            : "The request could not be completed. Review your information and try again.";
        return false;
    }
    [HttpGet] public async Task<IActionResult> Cart(CancellationToken ct) => View(await Read<CartDto>("api/v1/cart",ct));
    [HttpPost]
    public async Task<IActionResult> Add(Guid variantId,[Range(1,1000)] int quantity,CancellationToken ct)
    {
        if(!ModelState.IsValid) return BadRequest();
        var cart=await Read<CartDto>("api/v1/cart",ct);
        var existing=cart.Items.SingleOrDefault(x=>x.VariantId==variantId)?.Quantity ?? 0;
        if(existing+quantity > 1000) { TempData["StoreNotice"]="Quantity cannot exceed 1000."; return RedirectToAction(nameof(Cart)); }
        await Write(HttpMethod.Put,"api/v1/cart/items/"+variantId,new CartItemRequest(existing+quantity,cart.Version),ct);
        return RedirectToAction(nameof(Cart));
    }
    [HttpPost]
    public async Task<IActionResult> Quantity(Guid variantId,CartItemRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return BadRequest();
        await Write(HttpMethod.Put,"api/v1/cart/items/"+variantId,request,ct);
        return RedirectToAction(nameof(Cart));
    }
    [HttpPost]
    public async Task<IActionResult> Remove(Guid variantId,CartVersionRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return BadRequest();
        await Write(HttpMethod.Delete,"api/v1/cart/items/"+variantId,request,ct);
        return RedirectToAction(nameof(Cart));
    }
    [HttpGet]
    public async Task<IActionResult> Checkout(CancellationToken ct)
    {
        var cart=await Read<CartDto>("api/v1/cart",ct);
        if(cart.Items.Count==0) return RedirectToAction(nameof(Cart));
        return View(new CheckoutRequest(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,new("","",null,"","","","IN")));
    }
    [HttpPost]
    public async Task<IActionResult> Checkout(CheckoutRequest request,CancellationToken ct)
    {
        if(!ModelState.IsValid) return View(request);
        try
        {
            using var response=await Send(HttpMethod.Post,"api/v1/cart/checkout",request,ct);
            if(response.IsSuccessStatusCode)
            {
                var order=await response.Content.ReadFromJsonAsync<CheckoutDto>(ct);
                if(order is not null) return RedirectToAction(nameof(Order),new { id=order.OrderId });
            }
            ModelState.AddModelError("","Checkout could not complete. If prices or stock changed, review the cart again.");
        }
        catch(System.Text.Json.JsonException) { ModelState.AddModelError("","The store returned an invalid response. Retry this form with its original checkout key."); }
        catch(HttpRequestException) { ModelState.AddModelError("","The store is unavailable. Retry this form to recover the same checkout."); }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { ModelState.AddModelError("","The response timed out. Retry this form with its original checkout key."); }
        return View(request);
    }
    [HttpGet] public async Task<IActionResult> Orders([Range(1,10000)] int page=1,CancellationToken ct=default) =>
        !ModelState.IsValid ? BadRequest() : View(await Read<OrderPageDto>("api/v1/orders?page="+page+"&pageSize=12",ct));
    [HttpGet] public async Task<IActionResult> Order(Guid id,CancellationToken ct) => View(await Read<OrderDto>("api/v1/orders/"+id,ct));
    [HttpPost]
    public async Task<IActionResult> Payment(Guid id,PaymentRequest request,bool settle,CancellationToken ct)
    {
        if(!ModelState.IsValid) return BadRequest();
        var result=await financial.SendAsync("api/v1/orders/"+id+(settle?"/payment/settle":"/payment"),request,
            await HttpContext.GetTokenAsync("access_token"),id,ct);
        if(result.Completed) return RedirectToAction(nameof(Order),new { id });
        Response.StatusCode=result.Status;
        return View("FinancialRetry",new CommerceFlow.Web.Models.FinancialRetryModel(id,nameof(Payment),request.IdempotencyKey,
            request.Outcome.ToString(),settle,false,null,result.Message));
    }
    [HttpPost]
    public async Task<IActionResult> Cancel(Guid id,OrderActionRequest request,bool refund,CancellationToken ct)
    {
        if(!ModelState.IsValid) return BadRequest();
        var result=await financial.SendAsync("api/v1/orders/"+id+(refund?"/refund":"/cancel"),request,
            await HttpContext.GetTokenAsync("access_token"),id,ct);
        if(result.Completed) return RedirectToAction(nameof(Order),new { id });
        Response.StatusCode=result.Status;
        return View("FinancialRetry",new CommerceFlow.Web.Models.FinancialRetryModel(id,nameof(Cancel),request.IdempotencyKey,
            null,false,refund,request.Reason,result.Message));
    }
    public override async Task OnActionExecutionAsync(ActionExecutingContext context,ActionExecutionDelegate next)
    {
        if(configuration?["Commerce:ProcessingProfile"]=="Distributed")
        {
            var action=context.ActionDescriptor.RouteValues["action"];
            context.Result=HttpMethods.IsGet(Request.Method)?RedirectToAction(action,"DistributedStore",new{id=context.RouteData.Values["id"]}):Conflict("Use the distributed commerce route for this profile.");return;
        }
        var result=await next();
        if(result.Exception is HttpRequestException or System.Text.Json.JsonException ||
            result.Exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            Response.StatusCode=result.Exception is HttpRequestException { StatusCode:System.Net.HttpStatusCode.NotFound } ? 404 : 503;
            result.Result=View("StoreError");
            result.ExceptionHandled=true;
        }

    }
}



