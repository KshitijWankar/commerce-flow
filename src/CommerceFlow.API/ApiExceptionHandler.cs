using CommerceFlow.Application.Commerce;
using CommerceFlow.Application.Administration;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.API;

public sealed class ApiExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancellationToken)
    {
        var status = error switch
        {
            OwnedServiceUnavailableException => 503,
            ResourceNotFoundException => 404,
            SqlException { Number: 1205 or 1222 or 51000 } => 409,
            DbUpdateConcurrencyException => 409,
            ResourceConflictException => 409,
            DbUpdateException { InnerException: SqlException { Number: 547 or 2601 or 2627 or 1205 or 1222 or 51000 } } => 409,
            ArgumentException => 400,
            _ => 500
        };
        if (status == 500) return false; // Framework logs server failures; no SQL/secret detail returned.
        var sql=error is DbUpdateException { InnerException:SqlException nested } ? nested : error as SqlException;
        var retryable=error is OwnedServiceUnavailableException||sql?.Number is 1205 or 1222 or 51000;
        var code=error is OwnedServiceUnavailableException?"service_unavailable":retryable ? "transaction_contention" : error is DbUpdateConcurrencyException ? "stale_version" :
            status==409 ? "resource_conflict" : status==404 ? "not_found" : "invalid_request";
        context.Response.StatusCode = status;
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Extensions = { ["code"]=code, ["retryable"]=retryable, ["traceId"]=context.TraceIdentifier },
                Detail = error is ResourceConflictException ? error.Message : null,
                Title = status switch { 503 => "The authoritative service is unavailable. Retry the original operation later.", 404 => "Resource not found.", 409 => "Resource conflict. Reload and retry.", _ => "Invalid request." }
            }
        });
        return true;
    }
}






