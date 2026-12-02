using Ancorhash.Tests.Integration;

namespace Ancorhash.Tests.Docs;

/// <summary>
/// Gli esempi di docs/examples, quelli di "Verify it yourself" nel README: ogni
/// ricevuta deve continuare a passare tools/verify_receipt.py contro il suo output.
/// La verifica qui è offline: il file, la prova e il registry, senza leggere il
/// record da Sepolia. Basta un byte cambiato in un output o in una ricevuta per
/// farla fallire. Non usa anvil, quindi non è tra i test di integrazione e gira
/// anche senza Foundry; è saltato senza python3 nel PATH.
/// </summary>
public sealed class ExampleReceiptsTests
{
    /// <summary>Il relayer degli esempi: l'indirizzo sotto cui stanno i loro record su Sepolia.</summary>
    private const string Relayer = "0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B";

    /// <summary>Un output singolo e un run di tre: con meno ricevute manca un esempio.</summary>
    private const int FewestReceipts = 4;

    private const string ReceiptSuffix = ".receipt.json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheReceiptsOfDocsExamples_PassTheVerifierOffline_EachAgainstItsOutput_UnderTheRelayer()
    {
        Assert.SkipWhen(ReceiptVerifierScript.SkipReason is not null, ReceiptVerifierScript.SkipReason ?? string.Empty);
        var examples = Path.Combine(ExternalTools.RepositoryRoot, "docs", "examples");
        var receipts = Directory
            .EnumerateFiles(examples, "*" + ReceiptSuffix, SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.True(
            receipts.Count >= FewestReceipts,
            $"docs/examples ha {receipts.Count} ricevute, ne servono almeno {FewestReceipts}.");

        // Tutte, anche dopo la prima che non passa: il messaggio le elenca.
        await Assert.AllAsync(receipts, async receipt =>
        {
            var name = Path.GetRelativePath(ExternalTools.RepositoryRoot, receipt);
            var run = await ReceiptVerifierScript.RunAsync(receipt, OutputOf(receipt), new() { Anchorer = Relayer }, Ct);
            Assert.True(run.ExitCode == 0, $"{name}: {run}");
            Assert.Equal("OK", run.Lines[^1]);
        });
    }

    /// <summary>
    /// L'output di una ricevuta: l'unico altro file della stessa cartella con lo stesso
    /// nome prima di .receipt.json, come matched.csv per matched.receipt.json.
    /// </summary>
    private static string OutputOf(string receiptPath)
    {
        var name = Path.GetFileName(receiptPath)[..^ReceiptSuffix.Length];
        var outputs = Directory
            .EnumerateFiles(Path.GetDirectoryName(receiptPath)!)
            .Where(path => path != receiptPath && Path.GetFileNameWithoutExtension(path) == name)
            .ToList();
        Assert.True(
            outputs.Count == 1,
            $"{Path.GetRelativePath(ExternalTools.RepositoryRoot, receiptPath)}: accanto ci sono {outputs.Count} file " +
            $"di nome {name}, ne serve uno solo, il suo output.");
        return outputs[0];
    }
}
