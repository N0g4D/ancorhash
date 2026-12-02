using System.Diagnostics;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// tools/verify_receipt.py, il verificatore che definisce il formato delle ricevute,
/// eseguito come lo eseguirebbe chi ha in mano un output e la sua ricevuta:
/// <c>python3 tools/verify_receipt.py RECEIPT --file OUTPUT [--rpc URL] [--registry
/// ADDRESS] [--anchorer ADDRESS]</c>. Non contatta Ancorhash: legge i due file e,
/// con <c>--rpc</c>, il registry.
/// </summary>
internal static class ReceiptVerifierScript
{
    private const string Python = "python3";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    /// <summary>Motivo per saltare i test che usano il verificatore, se python3 manca.</summary>
    public static string? SkipReason { get; } = ExternalTools.IsOnPath(Python)
        ? null
        : $"{Python} non trovato nel PATH: test con tools/verify_receipt.py saltati.";

    /// <summary>Verifica una ricevuta contro il suo output, e contro il registry se c'è un RPC.</summary>
    /// <param name="receiptPath">Il file JSON della ricevuta.</param>
    /// <param name="outputPath">L'output a cui la ricevuta si riferisce.</param>
    /// <param name="options">Le opzioni dello script: il nodo, il registry e l'anchorer.</param>
    public static async Task<VerifierRun> RunAsync(
        string receiptPath,
        string outputPath,
        VerifierOptions options,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(Python)
        {
            WorkingDirectory = ExternalTools.RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(Path.Combine("tools", "verify_receipt.py"));
        startInfo.ArgumentList.Add(receiptPath);
        startInfo.ArgumentList.Add("--file");
        startInfo.ArgumentList.Add(outputPath);
        foreach (var (name, value) in new[]
        {
            ("--rpc", options.RpcUrl),
            ("--registry", options.Registry),
            ("--anchorer", options.Anchorer),
        })
        {
            if (value is not null)
            {
                startInfo.ArgumentList.Add(name);
                startInfo.ArgumentList.Add(value);
            }
        }

        using var process = Process.Start(startInfo)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new VerifierRun(process.ExitCode, await stdout, await stderr);
    }
}

/// <summary>Le opzioni di tools/verify_receipt.py: ognuna è passata solo se ha un valore.</summary>
internal sealed record VerifierOptions
{
    /// <summary><c>--rpc</c>: un nodo della rete della ricevuta. Senza, la verifica resta offline.</summary>
    public string? RpcUrl { get; init; }

    /// <summary>
    /// <c>--registry</c>: il registry da accettare su una rete di cui lo script non
    /// ne conosce uno, come anvil. Serve anche offline.
    /// </summary>
    public string? Registry { get; init; }

    /// <summary><c>--anchorer</c>: l'indirizzo sotto cui il record deve stare.</summary>
    public string? Anchorer { get; init; }
}

/// <summary>
/// Esito di un'esecuzione del verificatore: 0 se tutto corrisponde, con una riga per
/// controllo e "OK" su stdout; 1 altrimenti, con il motivo su stderr.
/// </summary>
internal sealed record VerifierRun(int ExitCode, string Output, string Error)
{
    /// <summary>Le righe che lo script ha stampato su stdout.</summary>
    public IReadOnlyList<string> Lines =>
        Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    public override string ToString() => $"exit {ExitCode}\nstdout:\n{Output}\nstderr:\n{Error}";
}
