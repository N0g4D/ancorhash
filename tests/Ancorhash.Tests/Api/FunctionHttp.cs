using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Invoca una Function HTTP con una richiesta in memoria e serializza la risposta
/// come l'host (System.Text.Json con i default web), per verificare il JSON esposto.
/// </summary>
internal static class FunctionHttp
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public static Task<FunctionResponse> PostJsonAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        object payload,
        params (string Name, string Value)[] headers) =>
        PostRawAsync(function, JsonSerializer.Serialize(payload), "application/json", headers);

    /// <param name="headers">Header della richiesta; lo stesso nome può comparire più volte.</param>
    public static Task<FunctionResponse> PostRawAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        string body,
        string contentType,
        params (string Name, string Value)[] headers) =>
        PostStreamAsync(
            function,
            new MemoryStream(Encoding.UTF8.GetBytes(body)),
            contentLength: null,
            TestContext.Current.CancellationToken,
            contentType,
            headers);

    /// <summary>
    /// Una richiesta POST di cui il test decide anche lo stream del body, l'header
    /// Content-Length e il token di cancellazione.
    /// </summary>
    /// <param name="contentLength">
    /// Null per una richiesta senza Content-Length, come con Transfer-Encoding: chunked.
    /// </param>
    /// <param name="cancellationToken">Il token che la Function riceve dall'host.</param>
    public static Task<FunctionResponse> PostStreamAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        Stream body,
        long? contentLength,
        CancellationToken cancellationToken,
        string contentType,
        params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = contentType;
        context.Request.ContentLength = contentLength;
        context.Request.Body = body;
        return InvokeAsync(function, context, headers, cancellationToken);
    }

    /// <summary>Una richiesta GET, senza body.</summary>
    public static Task<FunctionResponse> GetAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        return InvokeAsync(function, context, headers, TestContext.Current.CancellationToken);
    }

    private static async Task<FunctionResponse> InvokeAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        DefaultHttpContext context,
        (string Name, string Value)[] headers,
        CancellationToken cancellationToken)
    {
        foreach (var (name, value) in headers)
        {
            context.Request.Headers.Append(name, value);
        }

        var result = Assert.IsAssignableFrom<ObjectResult>(
            await function(context.Request, cancellationToken));
        var json = JsonSerializer.SerializeToElement(result.Value, result.Value!.GetType(), WebJson);
        return new FunctionResponse(result.StatusCode ?? StatusCodes.Status200OK, json, context.Response.Headers);
    }
}

/// <summary>Risposta di una Function: stato, JSON e gli header che la Function ha impostato.</summary>
internal sealed record FunctionResponse(int Status, JsonElement Body, IHeaderDictionary Headers)
{
    public void Deconstruct(out int status, out JsonElement body) => (status, body) = (Status, Body);
}
