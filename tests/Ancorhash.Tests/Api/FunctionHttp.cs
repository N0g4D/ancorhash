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
        params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return InvokeAsync(function, context, headers);
    }

    /// <summary>Una richiesta GET, senza body.</summary>
    public static Task<FunctionResponse> GetAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        return InvokeAsync(function, context, headers);
    }

    private static async Task<FunctionResponse> InvokeAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function,
        DefaultHttpContext context,
        (string Name, string Value)[] headers)
    {
        foreach (var (name, value) in headers)
        {
            context.Request.Headers.Append(name, value);
        }

        var result = Assert.IsAssignableFrom<ObjectResult>(
            await function(context.Request, TestContext.Current.CancellationToken));
        var json = JsonSerializer.SerializeToElement(result.Value, result.Value!.GetType(), WebJson);
        return new FunctionResponse(result.StatusCode ?? StatusCodes.Status200OK, json, context.Response.Headers);
    }
}

/// <summary>Risposta di una Function: stato, JSON e gli header che la Function ha impostato.</summary>
internal sealed record FunctionResponse(int Status, JsonElement Body, IHeaderDictionary Headers)
{
    public void Deconstruct(out int status, out JsonElement body) => (status, body) = (Status, Body);
}
