using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;

namespace Ancorhash.Tests.Fakes;

/// <summary>
/// Il minimo di FunctionContext che serve a invocare un middleware del worker su una
/// richiesta HTTP: l'HttpContext sta in Items, dove lo mette l'integrazione ASP.NET
/// Core e dove lo cerca context.GetHttpContext().
/// </summary>
internal sealed class FakeFunctionContext(HttpContext httpContext, CancellationToken cancellationToken) : FunctionContext
{
    // La chiave usata dall'estensione Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore.
    private const string HttpContextKey = "HttpRequestContext";

    public override IDictionary<object, object> Items { get; set; } =
        new Dictionary<object, object> { [HttpContextKey] = httpContext };

    public override CancellationToken CancellationToken => cancellationToken;

    public override string InvocationId => "test-invocation";

    public override string FunctionId => "test-function";

    public override TraceContext TraceContext => throw new NotSupportedException();

    public override BindingContext BindingContext => throw new NotSupportedException();

    public override RetryContext RetryContext => throw new NotSupportedException();

    public override IServiceProvider InstanceServices
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override FunctionDefinition FunctionDefinition => throw new NotSupportedException();

    public override IInvocationFeatures Features => throw new NotSupportedException();
}
