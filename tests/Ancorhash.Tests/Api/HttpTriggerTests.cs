using System.Reflection;
using Ancorhash.Api.Functions;
using Microsoft.Azure.Functions.Worker;

namespace Ancorhash.Tests.Api;

/// <summary>
/// I trigger HTTP così come li registra l'host: i test delle Function le chiamano
/// direttamente e non vedono né la route né il livello di autorizzazione.
/// </summary>
public sealed class HttpTriggerTests
{
    [Fact]
    public void TheEndpointsAreAnonymousAtTheTrigger_ExceptExtract_WhichStillNeedsAFunctionKey()
    {
        // Con AuthorizationLevel.Function l'host di Azure vuole una function key, che
        // una web app non può avere: demo e integrazioni si proteggono nel codice.
        var triggers = typeof(NotarizeFunction).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttribute<FunctionAttribute>() is not null)
            .Select(method =>
            {
                var trigger = Assert.Single(
                    method.GetParameters().Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()),
                    attribute => attribute is not null)!;
                return $"{method.GetCustomAttribute<FunctionAttribute>()!.Name}: "
                    + $"{string.Join(',', trigger.Methods ?? [])} {trigger.Route} ({trigger.AuthLevel})";
            })
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "Chains: get v1/chains (Anonymous)",
                "DemoChains: get v1/demo/chains (Anonymous)",
                "DemoNotarize: post v1/demo/notarize (Anonymous)",
                "Extract: post v1/extract (Function)",
                "Notarize: post v1/notarize (Anonymous)",
                "NotarizeBatch: post v1/notarize/batch (Anonymous)",
            ],
            triggers);
    }
}
