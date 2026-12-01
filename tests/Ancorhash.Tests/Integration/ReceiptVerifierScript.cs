using System.Diagnostics;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// tools/verify_receipt.py, il verificatore che definisce il formato delle ricevute,
/// eseguito come lo eseguirebbe chi ha in mano un output e la sua ricevuta:
/// <c>python3 tools/verify_receipt.py RECEIPT --file OUTPUT [--rpc URL]</c>. Non
/// contatta Ancorhash: legge i due file e, con <c>--rpc</c>, il registry.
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
    /// <param name="rpcUrl">Nodo della rete della ricevuta; senza, la verifica resta offline.</param>
    public static async Task<VerifierRun> RunAsync(
        string receiptPath,
        string outputPath,
        string? rpcUrl,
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
        if (rpcUrl is not null)
        {
            startInfo.ArgumentList.Add("--rpc");
            startInfo.ArgumentList.Add(rpcUrl);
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

/// <summary>
/// Esito di un'esecuzione del verificatore: 0 se tutto corrisponde, con le righe dei
/// controlli e "OK" su stdout; 1 altrimenti, con il motivo su stderr.
/// </summary>
internal sealed record VerifierRun(int ExitCode, string Output, string Error)
{
    public override string ToString() => $"exit {ExitCode}\nstdout:\n{Output}\nstderr:\n{Error}";
}
