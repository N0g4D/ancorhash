using System.Security.Cryptography;
using System.Text;
using Ancorhash.Tests.Api;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// Dalla richiesta alla verifica senza Ancorhash: gli output di un bot con le
/// ricevute salvate accanto, e tools/verify_receipt.py che le controlla, offline e
/// contro il registry su anvil. Il verificatore definisce il formato delle ricevute:
/// se una ricevuta non passa, è sbagliata la ricevuta. Saltati senza python3 nel
/// PATH. Le richieste si aspettano una receipt, quindi il relayer ha il timeout
/// predefinito di <see cref="AnvilFixture.CreateRelayer"/> (vedi PendingAnchoringTests).
/// </summary>
[Collection(AnvilCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReceiptVerifierTests(AnvilFixture anvil)
{
    private const int ChainId = AnvilFixture.ChainId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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
            var root = body.GetProperty("root").GetString();
            var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
            Assert.Equal(outputs.Count, receipts.Count);
            var receiptPaths = new List<string>();
            foreach (var (output, receipt) in outputs.Zip(receipts))
            {
                // La ricevuta così come arriva, salvata accanto al suo output.
                var receiptPath = Path.ChangeExtension(output.Path, ".receipt.json");
                await File.WriteAllTextAsync(receiptPath, receipt.GetRawText(), Ct);
                receiptPaths.Add(receiptPath);

                var offline = await ReceiptVerifierScript.RunAsync(receiptPath, output.Path, rpcUrl: null, Ct);
                Assert.True(offline.ExitCode == 0, offline.ToString());
                Assert.Contains("digest: matches the receipt", offline.Output);
                Assert.Contains($"proof: leads to root {root}", offline.Output);
                Assert.Contains("chain: not checked", offline.Output);

                var onChain = await ReceiptVerifierScript.RunAsync(receiptPath, output.Path, anvil.RpcUrl, Ct);
                Assert.True(onChain.ExitCode == 0, onChain.ToString());
                Assert.Contains("digest: matches the receipt", onChain.Output);
                Assert.Contains($"proof: leads to root {root}", onChain.Output);
                Assert.Contains("chain: recorded at ", onChain.Output);
                Assert.Contains($" under {anvil.RelayerAddress}", onChain.Output);
                Assert.EndsWith("OK", onChain.Output.TrimEnd());
            }

            // La ricevuta di un output non vale per un altro output dello stesso run,
            // né per lo stesso output con un byte in più.
            var another = await ReceiptVerifierScript.RunAsync(receiptPaths[0], outputs[1].Path, anvil.RpcUrl, Ct);
            Assert.True(another.ExitCode == 1, another.ToString());
            Assert.Contains("FAILED: the file does not match the digest in the receipt", another.Error);

            await File.AppendAllTextAsync(outputs[0].Path, "\n", Ct);
            var changed = await ReceiptVerifierScript.RunAsync(receiptPaths[0], outputs[0].Path, anvil.RpcUrl, Ct);
            Assert.True(changed.ExitCode == 1, changed.ToString());
            Assert.Contains("FAILED: the file does not match the digest in the receipt", changed.Error);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheReceiptOfASingleDigest_HasNoProof_AndPassesTheVerifierAgainstTheChain()
    {
        SkipWithoutAnvilOrPython();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var folder = Directory.CreateTempSubdirectory("ancorhash-single-");
        try
        {
            var output = WriteOutput(folder, "report.csv", $"run,{Guid.NewGuid()}\n");
            var payload = new { document_id = output.Name, document_hash = output.Digest, chain_id = ChainId };

            var (status, receipt) = await FunctionHttp.PostJsonAsync(api.RunAsync, payload, TestApiKeys.Header);

            Assert.Equal(StatusCodes.Status200OK, status);
            var receiptPath = Path.ChangeExtension(output.Path, ".receipt.json");
            await File.WriteAllTextAsync(receiptPath, receipt.GetRawText(), Ct);

            // Senza proof il verificatore cerca sul registry il digest stesso.
            var onChain = await ReceiptVerifierScript.RunAsync(receiptPath, output.Path, anvil.RpcUrl, Ct);
            Assert.True(onChain.ExitCode == 0, onChain.ToString());
            Assert.Contains("digest: matches the receipt", onChain.Output);
            Assert.DoesNotContain("proof:", onChain.Output);
            Assert.Contains("chain: recorded at ", onChain.Output);
            Assert.Contains($" under {anvil.RelayerAddress}", onChain.Output);
            Assert.EndsWith("OK", onChain.Output.TrimEnd());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Scrive un output del bot e ne calcola lo SHA-256, come farebbe il client.</summary>
    private static (string Name, string Path, string Digest) WriteOutput(DirectoryInfo folder, string name, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var path = Path.Combine(folder.FullName, name);
        File.WriteAllBytes(path, bytes);
        return (name, path, "0x" + Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private void SkipWithoutAnvilOrPython()
    {
        Assert.SkipWhen(anvil.SkipReason is not null, anvil.SkipReason ?? string.Empty);
        Assert.SkipWhen(ReceiptVerifierScript.SkipReason is not null, ReceiptVerifierScript.SkipReason ?? string.Empty);
    }
}
