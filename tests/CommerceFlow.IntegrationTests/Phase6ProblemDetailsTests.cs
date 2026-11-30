using CommerceFlow.API;
using CommerceFlow.Application.Administration;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;
public sealed class Phase6ProblemDetailsTests
{
    private sealed class Capture : IProblemDetailsService
    {
        public ProblemDetailsContext? Written {get;private set;}
        public ValueTask WriteAsync(ProblemDetailsContext context){Written=context;return ValueTask.CompletedTask;}
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context){Written=context;return ValueTask.FromResult(true);}
    }
    [Theory]
    [InlineData("version","stale_version",409)]
    [InlineData("conflict","resource_conflict",409)]
    [InlineData("argument","invalid_request",400)]
    [InlineData("missing","not_found",404)]
    public async Task Conflict_metadata_requires_review_and_never_exposes_framework_exception_details(string error,string code,int status)
    {
        var service=new Capture();var context=new DefaultHttpContext {TraceIdentifier="safe-trace"};
        Exception exception=error switch {
            "version"=>new DbUpdateConcurrencyException("Private SQL/framework detail"),
            "conflict"=>new ResourceConflictException("Review the current order."),
            "argument"=>new ArgumentException("Private validation detail"),
            _=>new ResourceNotFoundException()
        };
        Assert.True(await new ApiExceptionHandler(service).TryHandleAsync(context,exception,default));
        var problem=service.Written!.ProblemDetails;
        Assert.Equal(status,problem.Status);Assert.Equal(code,problem.Extensions["code"]);
        Assert.Equal(false,problem.Extensions["retryable"]);Assert.Equal("safe-trace",problem.Extensions["traceId"]);
        if(error!="conflict") Assert.Null(problem.Detail);
    }
}
