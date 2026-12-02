using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ancorhash.Core.Models;
using Ancorhash.Tests.Api;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// Dalla richiesta alla verifica senza Ancorhash: gli output di un bot con le
/// ricevute salvate accanto, e tools/verify_receipt.py che le controlla, offline e
/// contro il registry su anvil. Il verificatore definisce il formato delle ricevute:
/// se una ricevuta non passa, è sbagliata la ricevuta. Lo script non conosce un
/// registry su anvil, quindi qui lo riceve sempre con <c>--registry</c>, anche
/// offline. Saltati senza python3 nel PATH. Le richieste si aspettano una receipt,
/// quindi il relayer ha il timeout predefinito di <see cref="AnvilFixture.CreateRelayer"/>
/// (vedi PendingAnchoringTests).
/// </summary>
[Collection(AnvilCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReceiptVerifierTests(AnvilFixture anvil)
{
    private const int ChainId = AnvilFixture.ChainId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Senza un nodo: lo script controlla il file, la prova e il registry.</summary>
    private VerifierOptions Offline => new() { Registry = anvil.RegistryAddress };

    /// <summary>Con il nodo di anvil: lo script legge anche il record.</summary>
    private VerifierOptions OnChain => Offline with { RpcUrl = anvil.RpcUrl };

    [Fact]
    public async Task TheReceiptsOfAnAnchoredRun_SavedNextToTheirOutputs_PassTheVerifier_OfflineAndAgainstTheChain()
    {
        SkipWithoutAnvilOrPython();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var folder = Directory.CreateTempSubdirectory("ancorhash-run-");
        try
        {
            // Gli output restano al bot: al backend arrivano solo i loro SHA-256.
            var run = Guid.NewGuid();
            var outputs = Enumerable.Range(1, 5)
                .Select(i => WriteOutput(folder, $"report-{i}.csv", $"run,{run}\nreport,{i}\n"))
                .ToList();
            var payload = new
            {
                items = outputs.Select(output => new { document_id = output.Name, document_hash = output.Digest }),
                chain_id = ChainId,
            };

            var (status, body) = await FunctionHttp.PostJsonAsync(api.RunBatchAsync, payload, TestApiKeys.Header);

            Assert.Equal(StatusCodes.Status200OK, status);
            var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
            Assert.Equal(outputs.Count, receipts.Count);
            var receiptPaths = new List<string>();
            foreach (var (output, receipt) in outputs.Zip(receipts))
            {
                // La ricevuta così come arriva, salvata accanto al suo output.
                receiptPaths.Add(await SaveReceiptAsync(output, receipt));
                Assert.Equal(body.GetProperty("root").GetString(), receipt.GetProperty("root").GetString());
                await AssertPassesAsync(receiptPaths[^1], output.Path, receipt);
            }

            // La ricevuta di un output non vale per un altro output dello stesso run,
            // né per lo stesso output con un byte in più.
            var another = await ReceiptVerifierScript.RunAsync(receiptPaths[0], outputs[1].Path, OnChain, Ct);
            Assert.True(another.ExitCode == 1, another.ToString());
            Assert.Contains("FAILED: the file does not match the digest in the receipt", another.Error);

            await File.AppendAllTextAsync(outputs[0].Path, "\n", Ct);
            var changed = await ReceiptVerifierScript.RunAsync(receiptPaths[0], outputs[0].Path, OnChain, Ct);
            Assert.True(changed.ExitCode == 1, changed.ToString());
            Assert.Contains("FAILED: the file does not match the digest in the receipt", changed.Error);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheReceiptOfASingleOutput_FromNotarizeAndFromTheDemo_PassesTheVerifier_OfflineAndAgainstTheChain()
    {
        SkipWithoutAnvilOrPython();
        var relayer = anvil.CreateRelayer();
        var api = anvil.CreateNotarizeFunction(relayer);
        var demo = anvil.CreateDemoNotarizeFunction(relayer);
        var folder = Directory.CreateTempSubdirectory("ancorhash-single-");
        try
        {
            var report = WriteOutput(folder, "report.csv", $"run,{Guid.NewGuid()}\n");
            var (status, receipt) = await FunctionHttp.PostJsonAsync(
                api.RunAsync,
                new { document_id = report.Name, document_hash = report.Digest, chain_id = ChainId },
                TestApiKeys.Header);

            // Un run di un solo output: la prova è un hash solo, SHA-256(0x00 || digest).
            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Equal(RootOfOne(report.Digest), receipt.GetProperty("root").GetString());
            await AssertPassesAsync(await SaveReceiptAsync(report, receipt), report.Path, receipt);

            var upload = WriteOutput(folder, "upload.csv", $"demo,{Guid.NewGuid()}\n");
            var (demoStatus, demoReceipt) = await FunctionHttp.PostJsonAsync(
                demo.RunAsync,
                new
                {
                    document_id = upload.Name,
                    document_hash = upload.Digest,
                    chain_id = ChainId,
                    turnstile_token = FakeTurnstileValidator.ValidToken,
                });

            Assert.Equal(StatusCodes.Status200OK, demoStatus);
            Assert.Equal(RootOfOne(upload.Digest), demoReceipt.GetProperty("root").GetString());
            await AssertPassesAsync(await SaveReceiptAsync(upload, demoReceipt), upload.Path, demoReceipt);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AReceiptFromAnvil_PassesOnlyWithItsRegistry_AndOnlyUnderTheAnchorerTheVerifierIsToldToExpect()
    {
        SkipWithoutAnvilOrPython();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var folder = Directory.CreateTempSubdirectory("ancorhash-registry-");
        try
        {
            var report = WriteOutput(folder, "report.csv", $"run,{Guid.NewGuid()}\n");
            var (status, receipt) = await FunctionHttp.PostJsonAsync(
                api.RunAsync,
                new { document_id = report.Name, document_hash = report.Digest, chain_id = ChainId },
                TestApiKeys.Header);
            Assert.Equal(StatusCodes.Status200OK, status);
            var receiptPath = await SaveReceiptAsync(report, receipt);
            var registry = anvil.RegistryAddress.ToLowerInvariant();
            var relayer = anvil.RelayerAddress.ToLowerInvariant();

            // Il registry viene prima della chain: il verdetto è lo stesso offline e con il nodo.
            foreach (var rpcUrl in new[] { null, anvil.RpcUrl })
            {
                // Una ricevuta nomina il suo registry, e un contratto scritto apposta
                // risponderebbe qualunque orario: lo script non lo prende dalla ricevuta.
                var withoutRegistry = await ReceiptVerifierScript.RunAsync(
                    receiptPath, report.Path, new() { RpcUrl = rpcUrl }, Ct);
                Assert.True(withoutRegistry.ExitCode == 1, withoutRegistry.ToString());
                Assert.Contains(
                    $"FAILED: this script knows no AncorhashRegistry on chain {ChainId}", withoutRegistry.Error);

                // Un altro indirizzo, qui quello del relayer. Non quello del registry su
                // Sepolia: il deploy è deterministico, e su anvil l'indirizzo è lo stesso.
                var anotherRegistry = await ReceiptVerifierScript.RunAsync(
                    receiptPath, report.Path, new() { RpcUrl = rpcUrl, Registry = anvil.RelayerAddress }, Ct);
                Assert.True(anotherRegistry.ExitCode == 1, anotherRegistry.ToString());
                Assert.Contains(
                    $"FAILED: the receipt names the registry {registry}, not the one passed with --registry",
                    anotherRegistry.Error);

                var underTheRelayer = await ReceiptVerifierScript.RunAsync(
                    receiptPath,
                    report.Path,
                    new() { RpcUrl = rpcUrl, Registry = anvil.RegistryAddress, Anchorer = anvil.RelayerAddress },
                    Ct);
                Assert.True(underTheRelayer.ExitCode == 0, underTheRelayer.ToString());
                Assert.Equal("OK", underTheRelayer.Lines[^1]);

                // Un altro account di anvil: la ricevuta è di un record sotto il relayer.
                var underAnotherAddress = await ReceiptVerifierScript.RunAsync(
                    receiptPath,
                    report.Path,
                    new() { RpcUrl = rpcUrl, Registry = anvil.RegistryAddress, Anchorer = anvil.ExternalSignerAddress },
                    Ct);
                Assert.True(underAnotherAddress.ExitCode == 1, underAnotherAddress.ToString());
                Assert.Contains(
                    $"FAILED: the receipt is for a record under {relayer}, not under the address passed with --anchorer",
                    underAnotherAddress.Error);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheForgedReceiptOfAppendixD_FailsAgainstTheChain_BecauseTheCraftedFileWasRecordedAsARunOfOne()
    {
        SkipWithoutAnvilOrPython();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var folder = Directory.CreateTempSubdirectory("ancorhash-forgery-");
        try
        {
            // Il file costruito apposta: 0x01 e due hash di foglia, così che il suo
            // SHA-256 sia l'hash di un nodo. Chi lo ha scritto lo fa ancorare.
            var crafted = WriteOutput(folder, "crafted.bin", Convert.FromHexString(FileThatPassesAsANode.ContentHex));
            Assert.Equal(FileThatPassesAsANode.Digest, crafted.Digest);

            var (status, receipt) = await FunctionHttp.PostJsonAsync(
                api.RunAsync,
                new { document_id = crafted.Name, document_hash = crafted.Digest, chain_id = ChainId },
                TestApiKeys.Header);

            // Sul registry va la radice del run di un solo output: del digest così
            // com'è, che è la radice della ricevuta falsa, non c'è nessun record.
            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Equal(FileThatPassesAsANode.RootOfOne, receipt.GetProperty("root").GetString());
            Assert.NotEqual(0L, await anvil.GetAnchoredAtAsync(Parse(FileThatPassesAsANode.RootOfOne), anvil.RelayerAddress));
            Assert.Equal(0L, await anvil.GetAnchoredAtAsync(Parse(FileThatPassesAsANode.Digest), anvil.RelayerAddress));

            // La ricevuta falsa: un documento che l'API non ha mai visto, in un run di
            // due che avrebbe per radice lo SHA-256 del file costruito.
            var claimed = WriteOutput(
                folder, "never-anchored.pdf", Encoding.UTF8.GetBytes(FileThatPassesAsANode.ClaimedOutput.Content));
            var forgedPath = Path.Combine(folder.FullName, "never-anchored.receipt.json");
            await File.WriteAllTextAsync(
                forgedPath,
                FileThatPassesAsANode.ForgedReceipt(ChainId, anvil.RegistryAddress, anvil.RelayerAddress),
                Ct);

            // La sua prova è valida: offline il verificatore la accetta.
            var offline = await ReceiptVerifierScript.RunAsync(forgedPath, claimed.Path, Offline, Ct);
            Assert.True(offline.ExitCode == 0, offline.ToString());
            Assert.Contains($"proof: leads to root {FileThatPassesAsANode.Digest}", offline.Lines);

            // Contro la chain no: sotto il relayer quella radice non c'è.
            var onChain = await ReceiptVerifierScript.RunAsync(forgedPath, claimed.Path, OnChain, Ct);
            Assert.True(onChain.ExitCode == 1, onChain.ToString());
            Assert.Contains("FAILED: the registry has no record of it under this anchorer", onChain.Error);

            // La ricevuta che l'API ha restituito per il file, invece, passa.
            await AssertPassesAsync(await SaveReceiptAsync(crafted, receipt), crafted.Path, receipt);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>
    /// La ricevuta passa il verificatore, offline e contro anvil, e lo script stampa
    /// una riga per controllo: il file, la prova, il registry e il record.
    /// </summary>
    private async Task AssertPassesAsync(string receiptPath, string outputPath, JsonElement receipt)
    {
        var digest = "digest: matches the receipt";
        var proof = $"proof: leads to root {receipt.GetProperty("root").GetString()}";
        var registry = $"registry: {anvil.RegistryAddress.ToLowerInvariant()} on chain {ChainId}, accepted with --registry";
        var anchoredAt = DateTimeOffset.FromUnixTimeSeconds(receipt.GetProperty("anchored_at_unix").GetInt64())
            .ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);

        var offline = await ReceiptVerifierScript.RunAsync(receiptPath, outputPath, Offline, Ct);
        Assert.True(offline.ExitCode == 0, offline.ToString());
        Assert.Equal(
            [digest, proof, registry, "chain: not checked (pass --rpc to read the record)", "OK"],
            offline.Lines);

        var onChain = await ReceiptVerifierScript.RunAsync(receiptPath, outputPath, OnChain, Ct);
        Assert.True(onChain.ExitCode == 0, onChain.ToString());
        Assert.Equal(
            [digest, proof, registry, $"chain: recorded at {anchoredAt} under {anvil.RelayerAddress}", "OK"],
            onChain.Lines);
    }

    /// <summary>Salva la ricevuta così come arriva, accanto al suo output.</summary>
    private static async Task<string> SaveReceiptAsync((string Name, string Path, string Digest) output, JsonElement receipt)
    {
        var receiptPath = Path.ChangeExtension(output.Path, ".receipt.json");
        await File.WriteAllTextAsync(receiptPath, receipt.GetRawText(), Ct);
        return receiptPath;
    }

    /// <summary>Scrive un output del bot e ne calcola lo SHA-256, come farebbe il client.</summary>
    private static (string Name, string Path, string Digest) WriteOutput(DirectoryInfo folder, string name, string content) =>
        WriteOutput(folder, name, Encoding.UTF8.GetBytes(content));

    private static (string Name, string Path, string Digest) WriteOutput(DirectoryInfo folder, string name, byte[] content)
    {
        var path = Path.Combine(folder.FullName, name);
        File.WriteAllBytes(path, content);
        return (name, path, "0x" + Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    /// <summary>La radice del run di un solo output con questo digest, in forma canonica.</summary>
    private static string RootOfOne(string digest) => RunOfOne.RootOf(Parse(digest)).ToString();

    private static Digest Parse(string hex) =>
        Digest.TryParse(hex, out var digest)
            ? digest
            : throw new FormatException($"{hex} non è un digest.");

    private void SkipWithoutAnvilOrPython()
    {
        Assert.SkipWhen(anvil.SkipReason is not null, anvil.SkipReason ?? string.Empty);
        Assert.SkipWhen(ReceiptVerifierScript.SkipReason is not null, ReceiptVerifierScript.SkipReason ?? string.Empty);
    }
}
