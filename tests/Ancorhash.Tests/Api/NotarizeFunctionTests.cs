using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ancorhash.Api.Functions;
using Ancorhash.Api.Http;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Services;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Azure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Ancorhash.Tests.TestVectors;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Mapping HTTP di /notarize e /notarize/batch, gli endpoint delle integrazioni,
/// con il servizio reale e un relayer finto che segue le regole del registry: la
/// chiave API e il suo rate limit (il controllo comune, <see cref="ApiKeyGate"/>),
/// poi le ricevute, con i vettori di docs/tasks/02-merkle-roots.md: quella di un
/// solo output, che è un run di uno (appendici C e D), e quelle di un run con le
/// prove di Merkle dell'appendice B. Le risposte sono serializzate come nell'host
/// (System.Text.Json, default web), per verificare il JSON esposto.
/// </summary>
public sealed class NotarizeFunctionTests
{
    private const int ChainId = FakeRegistryRelayer.ChainId;
    private const string OtherHex = "0x8d3a1c6f2b9e4d7a5c0b3e6f9a2d5c8b1e4f7a0d3c6b9e2f5a8d1c4b7e0f3a6d";

    private readonly FakeRegistryRelayer _relayer = new();
    private readonly LogRecorder _logs = new();
    private readonly NotarizeFunction _function;

    public NotarizeFunctionTests() => _function = CreateFunction(requestsPerMinutePerKey: 60);

    [Fact]
    public async Task Notarize_TheDigestOfAppendixC_AnchorsTheRootOfARunOfOne_AndReturns200WithItsReceipt()
    {
        var (status, body) = await PostAsync(_function.RunAsync, Single("fattura-42.pdf", AncorhashHex));

        // Al relayer arriva un solo valore, la radice dell'appendice C: mai il digest
        // del client così com'è.
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(AncorhashAloneRoot, Assert.Single(Assert.Single(_relayer.Calls)).ToString());

        // La ricevuta di quell'output, con status e already_anchored.
        Assert.Equal(
            [
                "status", "version", "document_id", "digest", "proof", "root", "chain_id", "registry", "anchorer",
                "anchored_at", "anchored_at_unix", "tx_hash", "already_anchored", "explorer_url",
            ],
            Names(body));
        Assert.Equal("success", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("version").GetInt32());
        Assert.Equal("fattura-42.pdf", body.GetProperty("document_id").GetString());
        Assert.Equal(AncorhashHex, body.GetProperty("digest").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(body);
        Assert.Equal(AncorhashAloneRoot, body.GetProperty("root").GetString());
        Assert.Equal(ChainId, body.GetProperty("chain_id").GetInt32());
        Assert.Equal(FakeRegistryRelayer.Registry, body.GetProperty("registry").GetString());
        Assert.Equal(FakeRegistryRelayer.Anchorer, body.GetProperty("anchorer").GetString());
        Assert.Equal("2026-11-22T10:15:30Z", body.GetProperty("anchored_at").GetString());
        Assert.Equal(1795342530, body.GetProperty("anchored_at_unix").GetInt64());
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("tx_hash").GetString());
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(
            "https://sepolia.etherscan.io/tx/" + FakeRegistryRelayer.TransactionHash(1),
            body.GetProperty("explorer_url").GetString());
        Assert.False(body.TryGetProperty("wallet_address", out _));
    }

    [Fact]
    public async Task Notarize_SameDigestTwice_Returns200BothTimes_WithTheSameTimeAndOneTransaction()
    {
        var (firstStatus, first) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));
        _relayer.BlockTime = _relayer.BlockTime.AddMinutes(5);
        var (secondStatus, second) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashBase64));

        Assert.Equal(StatusCodes.Status200OK, firstStatus);
        Assert.Equal(StatusCodes.Status200OK, secondStatus);
        Assert.Equal(first.GetProperty("digest").GetString(), second.GetProperty("digest").GetString());
        Assert.Equal(AncorhashAloneRoot, second.GetProperty("root").GetString());
        Assert.True(JsonElement.DeepEquals(first.GetProperty("proof"), second.GetProperty("proof")));
        Assert.Equal(first.GetProperty("anchored_at").GetString(), second.GetProperty("anchored_at").GetString());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("tx_hash").ValueKind);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("explorer_url").ValueKind);
        Assert.True(second.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.All(_relayer.Calls, call => Assert.Equal(AncorhashAloneRoot, Assert.Single(call).ToString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSameDigest_ToNotarizeAndAloneToTheBatch_IsOneRecord_WhicheverComesFirst(bool batchFirst)
    {
        Task<FunctionResponse> Notarize() => PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));
        Task<FunctionResponse> NotarizeAlone() => PostAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashBase64)));

        var (firstStatus, first) = await (batchFirst ? NotarizeAlone() : Notarize());
        var (secondStatus, second) = await (batchFirst ? Notarize() : NotarizeAlone());

        Assert.Equal(StatusCodes.Status200OK, firstStatus);
        Assert.Equal(StatusCodes.Status200OK, secondStatus);
        Assert.False(first.GetProperty("already_anchored").GetBoolean());
        Assert.True(second.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(AncorhashAloneRoot, first.GetProperty("root").GetString());
        Assert.Equal(AncorhashAloneRoot, second.GetProperty("root").GetString());
        Assert.Equal(1, _relayer.TransactionCount);
    }

    [Fact]
    public async Task TheReceiptOfNotarize_IsTheOneABatchOfThatDigestAloneGives()
    {
        // Due registry vuoti: in entrambi il digest è nuovo, e la transazione è la prima.
        var (_, single) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));
        var other = CreateFunction(requestsPerMinutePerKey: 60, new FakeRegistryRelayer());
        var (_, batch) = await PostAsync(other.RunBatchAsync, Batch(("a.pdf", AncorhashHex)));

        // Un solo tipo di ricevuta: la risposta di /notarize ha in più status e already_anchored.
        var receipt = Assert.Single(batch.GetProperty("receipts").EnumerateArray());
        Assert.Equal(Names(receipt), Names(single).Where(name => name is not ("status" or "already_anchored")));
        foreach (var name in Names(receipt))
        {
            Assert.True(JsonElement.DeepEquals(receipt.GetProperty(name), single.GetProperty(name)), name);
        }
    }

    [Fact]
    public async Task Notarize_TheCraftedFileOfAppendixD_RecordsTheRootOfARunOfOne_SoTheForgedReceiptPointsAtNoRecord()
    {
        // 65 byte, 0x01 e due hash di foglia: lo SHA-256 del file è l'hash di un nodo.
        var crafted = Convert.FromHexString(FileThatPassesAsANode.ContentHex);
        Assert.Equal(65, crafted.Length);
        Assert.Equal(FileThatPassesAsANode.Digest, Hex(SHA256.HashData(crafted)));

        var (status, body) = await PostAsync(_function.RunAsync, Single("crafted.bin", FileThatPassesAsANode.Digest));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(FileThatPassesAsANode.RootOfOne, body.GetProperty("root").GetString());

        // La prova della ricevuta falsa è valida: porta dal digest di un documento che
        // l'API non ha mai visto allo SHA-256 del file.
        using var forged = JsonDocument.Parse(FileThatPassesAsANode.ForgedReceipt(
            ChainId, FakeRegistryRelayer.Registry, FakeRegistryRelayer.Anchorer));
        var claimed = SHA256.HashData(Encoding.UTF8.GetBytes(FileThatPassesAsANode.ClaimedOutput.Content));
        Assert.Equal(Hex(claimed), forged.RootElement.GetProperty("digest").GetString());
        Assert.Equal(FileThatPassesAsANode.Digest, forged.RootElement.GetProperty("root").GetString());
        Assert.True(MerkleTree.Verify(claimed, ReceiptJson.ProofOf(forged.RootElement), SHA256.HashData(crafted)));

        // Ma quel valore al relayer non è mai arrivato: sul registry c'è la radice del
        // run di un solo output, e la radice della ricevuta falsa non ha nessun record.
        Assert.Equal(FileThatPassesAsANode.RootOfOne, Assert.Single(Assert.Single(_relayer.Calls)).ToString());
    }

    [Fact]
    public async Task Notarize_WhenTheReceiptIsLate_Returns202WithThePendingTransaction()
    {
        _relayer.LeaveTransactionsPending = true;

        var (status, body) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));

        Assert.Equal(StatusCodes.Status202Accepted, status);
        Assert.Equal("pending", body.GetProperty("status").GetString());
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("tx_hash").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("anchored_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("anchored_at_unix").ValueKind);
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.EndsWith(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("explorer_url").GetString());

        // La prova è già quella definitiva: manca solo l'orario.
        Assert.Equal(AncorhashAloneRoot, body.GetProperty("root").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(body);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0xd8dA6BF26964aF9D7eEd9e03E53415D37aA96045")]
    [InlineData("0x0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task Notarize_InvalidDigest_Returns400(string documentHash)
    {
        var (status, body) = await PostAsync(_function.RunAsync, Single("a.pdf", documentHash));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("error", body.GetProperty("status").GetString());
        Assert.Equal(
            "document_hash must be a 32-byte digest: 64 hex characters (with or without the 0x prefix) or Base64. The zero digest is not allowed.",
            body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task Notarize_ADocumentIdOf256Characters_IsAccepted_AndOneOf257_Returns400()
    {
        var longest = new string('a', 256);

        var (accepted, receipt) = await PostAsync(_function.RunAsync, Single(longest, AncorhashHex));
        var (status, body) = await PostAsync(_function.RunAsync, Single(longest + "a", OtherHex));

        Assert.Equal(StatusCodes.Status200OK, accepted);
        Assert.Equal(longest, receipt.GetProperty("document_id").GetString());
        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("document_id must be at most 256 characters.", body.GetProperty("detail").GetString());
        Assert.Single(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeBatch_ADocumentIdOf257Characters_Returns400NamingTheItem()
    {
        var (status, body) = await PostAsync(
            _function.RunBatchAsync, Batch(("a.pdf", AncorhashHex), (new string('b', 257), OtherHex)));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("items[1].document_id must be at most 256 characters.", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task Notarize_UnsupportedChain_Returns400()
    {
        var payload = new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = 1 };

        var (status, body) = await PostAsync(_function.RunAsync, payload);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("The EVM network with chain_id 1 is not supported.", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Notarize_NodeUnreachable_Returns502()
    {
        _relayer.Failure = new BlockchainUnavailableException("RPC giù");

        var (status, body) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));

        Assert.Equal(StatusCodes.Status502BadGateway, status);
        Assert.Equal(
            "The blockchain node could not be reached. Try again later.",
            body.GetProperty("detail").GetString());
        Assert.DoesNotContain("RPC giù", body.GetRawText());
    }

    [Fact]
    public async Task AFailedTransaction_Returns500WithAFixedMessage_AndTheExceptionGoesOnlyToTheLog()
    {
        _relayer.Failure = new BlockchainTransactionException(
            "Broadcast rifiutato dal nodo RPC (chain 11155111) dopo 3 tentativi: insufficient funds for gas * price + value",
            new InvalidOperationException("balance 0, tx cost 2500000000000000"));

        var single = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));
        var batch = await PostAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashHex)));

        foreach (var (status, body) in new[] { single, batch })
        {
            Assert.Equal(StatusCodes.Status500InternalServerError, status);
            Assert.Equal(["status", "detail"], Names(body));
            Assert.Equal("error", body.GetProperty("status").GetString());
            Assert.Equal(
                "The transaction failed. Sending the same request again is safe.",
                body.GetProperty("detail").GetString());
            // Né il messaggio dell'eccezione né quello della sua causa.
            Assert.DoesNotContain("insufficient funds", body.GetRawText());
            Assert.DoesNotContain("balance", body.GetRawText());
        }

        Assert.Contains("insufficient funds for gas", _logs.Text);
        Assert.Contains("balance 0, tx cost 2500000000000000", _logs.Text);
    }

    [Fact]
    public async Task AnUnexpectedException_Returns500WithAFixedMessage_AndIsLoggedWithTheException()
    {
        // Un Key Vault che rifiuta la firma: un'eccezione che il relayer non traduce.
        _relayer.Failure = new RequestFailedException(
            403, "Caller is not authorized to perform action on resource. Vault: ancorhash-kv;location=northeurope");

        var single = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));
        var batch = await PostAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashHex)));

        foreach (var (status, body) in new[] { single, batch })
        {
            Assert.Equal(StatusCodes.Status500InternalServerError, status);
            Assert.Equal(["status", "detail"], Names(body));
            Assert.Equal("error", body.GetProperty("status").GetString());
            Assert.Equal(
                "Internal error. Sending the same request again is safe.",
                body.GetProperty("detail").GetString());
            Assert.DoesNotContain("authorized", body.GetRawText());
            Assert.DoesNotContain("ancorhash-kv", body.GetRawText());
        }

        Assert.Contains("Error: Notarize: errore inatteso", _logs.Text);
        Assert.Contains("Error: NotarizeBatch: errore inatteso", _logs.Text);
        Assert.Contains("Azure.RequestFailedException", _logs.Text);
        Assert.Contains("Vault: ancorhash-kv", _logs.Text);
    }

    [Fact]
    public async Task ATimeoutInsideTheApi_IsAnUnexpectedException_NotACancellation()
    {
        // La richiesta è ancora viva: a scadere è stata un'attesa interna.
        _relayer.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");

        var (status, body) = await PostAsync(_function.RunAsync, Single("a.pdf", AncorhashHex));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(
            "Internal error. Sending the same request again is safe.",
            body.GetProperty("detail").GetString());
        Assert.Contains("HttpClient.Timeout", _logs.Text);
    }

    [Fact]
    public async Task WhenTheBodyCannotBeRead_Returns500WithTheFixedMessage_AndTheExceptionGoesOnlyToTheLog()
    {
        // Non solo l'ancoraggio: ogni eccezione dell'endpoint finisce nello stesso 500.
        var (status, body) = await FunctionHttp.PostStreamAsync(
            _function.RunAsync,
            new BrokenBody(),
            contentLength: null,
            TestContext.Current.CancellationToken,
            "application/json",
            TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(
            "Internal error. Sending the same request again is safe.",
            body.GetProperty("detail").GetString());
        Assert.DoesNotContain("10.0.0.5", body.GetRawText());
        Assert.Contains("Connection reset by peer 10.0.0.5:44321", _logs.Text);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task WhenTheClientGoesAwayDuringTheAnchoring_TheCancellationIsNotTurnedIntoAnError()
    {
        // Il token è ancora vivo mentre la Function legge la richiesta: si spegne quando
        // il relayer sta già lavorando, come durante l'attesa di una receipt.
        using var gone = new CancellationTokenSource();
        _relayer.OnAnchor = gone.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FunctionHttp.PostStreamAsync(
            _function.RunAsync,
            new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(Single("a.pdf", AncorhashHex))),
            contentLength: null,
            gone.Token,
            "application/json",
            TestApiKeys.Header));

        Assert.Single(_relayer.Calls);
        Assert.DoesNotContain("Error:", _logs.Text);
    }

    [Fact]
    public async Task WhenTheClientIsAlreadyGone_TheCancellationIsNotTurnedIntoAnError()
    {
        // Qui la cancellazione arriva già alla lettura del body: al relayer non si arriva.
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FunctionHttp.PostStreamAsync(
            _function.RunAsync,
            new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(Single("a.pdf", AncorhashHex))),
            contentLength: null,
            gone.Token,
            "application/json",
            TestApiKeys.Header));

        Assert.Empty(_relayer.Calls);
        Assert.DoesNotContain("Error:", _logs.Text);
    }

    [Theory]
    [InlineData("text/plain", "{}", "The body must be JSON (Content-Type: application/json).")]
    [InlineData("application/json", "{ not json", "Invalid JSON body.")]
    [InlineData("application/json", "{\"chain_id\": \"Sepolia\"}", "Invalid JSON body.")]
    [InlineData("application/json", "", "Invalid JSON body.")]
    [InlineData("application/json", "null", "The request body is missing.")]
    public async Task Notarize_MalformedBody_Returns400(string contentType, string rawBody, string expectedDetail)
    {
        var (status, body) = await FunctionHttp.PostRawAsync(_function.RunAsync, rawBody, contentType, TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal(expectedDetail, body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task NotarizeBatch_TheRunOfAppendixB_Returns200WithTheRoot_AndOneReceiptPerItemInTheRequestedOrder()
    {
        _relayer.BlockTime = new DateTimeOffset(2026, 12, 1, 10, 15, 30, TimeSpan.Zero);

        var (status, body) = await PostAsync(_function.RunBatchAsync, Batch(RunOfThreeOutputs.Outputs));

        // Una transazione, e al relayer solo la radice.
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.Equal(RunOfThreeOutputs.Root, Assert.Single(Assert.Single(_relayer.Calls)).ToString());

        Assert.Equal(
            [
                "status", "root", "tree_size", "chain_id", "registry", "anchorer", "anchored_at",
                "anchored_at_unix", "tx_hash", "already_anchored", "explorer_url", "receipts",
            ],
            Names(body));
        Assert.Equal("success", body.GetProperty("status").GetString());
        Assert.Equal(RunOfThreeOutputs.Root, body.GetProperty("root").GetString());
        Assert.Equal(RunOfThreeOutputs.TreeSize, body.GetProperty("tree_size").GetInt32());
        Assert.Equal(ChainId, body.GetProperty("chain_id").GetInt32());
        Assert.Equal(FakeRegistryRelayer.Registry, body.GetProperty("registry").GetString());
        Assert.Equal(FakeRegistryRelayer.Anchorer, body.GetProperty("anchorer").GetString());
        Assert.Equal("2026-12-01T10:15:30Z", body.GetProperty("anchored_at").GetString());
        Assert.Equal(1796120130, body.GetProperty("anchored_at_unix").GetInt64());
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("tx_hash").GetString());
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(
            "https://sepolia.etherscan.io/tx/" + FakeRegistryRelayer.TransactionHash(1),
            body.GetProperty("explorer_url").GetString());

        // Ogni ricevuta ripete quello che serve a verificarla da sola, accanto al suo output.
        var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(RunOfThreeOutputs.Outputs.Count, receipts.Count);
        foreach (var (output, receipt) in RunOfThreeOutputs.Outputs.Zip(receipts))
        {
            Assert.Equal(
                [
                    "version", "document_id", "digest", "proof", "root", "chain_id", "registry", "anchorer",
                    "anchored_at", "anchored_at_unix", "tx_hash", "explorer_url",
                ],
                Names(receipt));
            Assert.Equal(1, receipt.GetProperty("version").GetInt32());
            Assert.Equal(output.DocumentId, receipt.GetProperty("document_id").GetString());
            Assert.Equal(output.Digest, receipt.GetProperty("digest").GetString());
            AssertProof(output, receipt.GetProperty("proof"));
            Assert.Equal(RunOfThreeOutputs.Root, receipt.GetProperty("root").GetString());
            Assert.Equal(ChainId, receipt.GetProperty("chain_id").GetInt32());
            Assert.Equal(FakeRegistryRelayer.Registry, receipt.GetProperty("registry").GetString());
            Assert.Equal(FakeRegistryRelayer.Anchorer, receipt.GetProperty("anchorer").GetString());
            Assert.Equal("2026-12-01T10:15:30Z", receipt.GetProperty("anchored_at").GetString());
            Assert.Equal(1796120130, receipt.GetProperty("anchored_at_unix").GetInt64());
            Assert.Equal(FakeRegistryRelayer.TransactionHash(1), receipt.GetProperty("tx_hash").GetString());
            Assert.Equal(
                "https://sepolia.etherscan.io/tx/" + FakeRegistryRelayer.TransactionHash(1),
                receipt.GetProperty("explorer_url").GetString());
        }
    }

    [Fact]
    public async Task NotarizeBatch_SameRunInAnotherOrderAndWithADuplicate_Returns200AlreadyAnchored_WithTheSameRootAndReceipts()
    {
        var (first, second, third) = (RunOfThreeOutputs.Outputs[0], RunOfThreeOutputs.Outputs[1], RunOfThreeOutputs.Outputs[2]);
        var (_, original) = await PostAsync(_function.RunBatchAsync, Batch([first, second, third]));
        _relayer.BlockTime = _relayer.BlockTime.AddMinutes(5);

        // Un altro ordine, e lo stesso file due volte: con un altro nome e in Base64.
        var (status, retry) = await PostAsync(
            _function.RunBatchAsync,
            Batch(
                (third.DocumentId, third.Digest),
                (first.DocumentId, first.Digest),
                ("copia-della-001.pdf", Convert.ToBase64String(Convert.FromHexString(first.Digest[2..]))),
                (second.DocumentId, second.Digest)));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.Equal("success", retry.GetProperty("status").GetString());
        Assert.True(retry.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(JsonValueKind.Null, retry.GetProperty("tx_hash").ValueKind);
        Assert.Equal(JsonValueKind.Null, retry.GetProperty("explorer_url").ValueKind);
        Assert.Equal(RunOfThreeOutputs.Root, retry.GetProperty("root").GetString());
        Assert.Equal(RunOfThreeOutputs.TreeSize, retry.GetProperty("tree_size").GetInt32());
        Assert.Equal(original.GetProperty("anchored_at").GetString(), retry.GetProperty("anchored_at").GetString());

        // Una ricevuta per elemento, nell'ordine di questa richiesta. I due elementi
        // con lo stesso digest condividono la foglia, e ognuno tiene il suo document_id.
        var receipts = retry.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(
            [third.DocumentId, first.DocumentId, "copia-della-001.pdf", second.DocumentId],
            receipts.Select(receipt => receipt.GetProperty("document_id").GetString()));
        foreach (var (output, receipt) in new[] { third, first, first, second }.Zip(receipts))
        {
            // La stessa ricevuta del primo run, salvo la transazione: già ancorata, nessuna.
            var issued = original.GetProperty("receipts").EnumerateArray()
                .Single(other => other.GetProperty("digest").GetString() == output.Digest);
            Assert.Equal(output.Digest, receipt.GetProperty("digest").GetString());
            AssertProof(output, receipt.GetProperty("proof"));
            foreach (var same in new[] { "version", "proof", "root", "chain_id", "registry", "anchorer", "anchored_at", "anchored_at_unix" })
            {
                Assert.True(
                    JsonElement.DeepEquals(issued.GetProperty(same), receipt.GetProperty(same)),
                    $"{same} di {output.DocumentId}");
            }

            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("tx_hash").ValueKind);
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("explorer_url").ValueKind);
        }
    }

    [Fact]
    public async Task NotarizeBatch_OfOneItem_AnchorsTheRootOfAppendixC_WithAnEmptyAuditPath()
    {
        var (status, body) = await PostAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashBase64)));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(AncorhashAloneRoot, Assert.Single(Assert.Single(_relayer.Calls)).ToString());
        Assert.Equal(AncorhashAloneRoot, body.GetProperty("root").GetString());
        Assert.Equal(1, body.GetProperty("tree_size").GetInt32());
        var receipt = Assert.Single(body.GetProperty("receipts").EnumerateArray());
        Assert.Equal(AncorhashHex, receipt.GetProperty("digest").GetString());
        Assert.Equal(AncorhashAloneRoot, receipt.GetProperty("root").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(receipt);
    }

    [Fact]
    public async Task NotarizeBatch_WhenTheReceiptIsLate_Returns202_WithTheProofsAlreadyFinalAndNoTimeYet()
    {
        _relayer.LeaveTransactionsPending = true;

        var (status, body) = await PostAsync(_function.RunBatchAsync, Batch(RunOfThreeOutputs.Outputs));

        Assert.Equal(StatusCodes.Status202Accepted, status);
        Assert.Equal("pending", body.GetProperty("status").GetString());
        Assert.Equal(RunOfThreeOutputs.Root, body.GetProperty("root").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("anchored_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("anchored_at_unix").ValueKind);
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("tx_hash").GetString());
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.EndsWith(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("explorer_url").GetString());

        var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(RunOfThreeOutputs.Outputs.Count, receipts.Count);
        foreach (var (output, receipt) in RunOfThreeOutputs.Outputs.Zip(receipts))
        {
            AssertProof(output, receipt.GetProperty("proof"));
            Assert.Equal(RunOfThreeOutputs.Root, receipt.GetProperty("root").GetString());
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("anchored_at").ValueKind);
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("anchored_at_unix").ValueKind);
            Assert.Equal(FakeRegistryRelayer.TransactionHash(1), receipt.GetProperty("tx_hash").GetString());
        }
    }

    [Fact]
    public async Task NotarizeBatch_OfOneThousandItems_Returns200WithOneThousandReceiptsUnderOneRoot()
    {
        var payload = Batch(Enumerable.Range(1, 1000).Select(i => ($"doc-{i}", $"0x{i:x64}")).ToArray());

        var (status, body) = await PostAsync(_function.RunBatchAsync, payload);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.Single(Assert.Single(_relayer.Calls));
        Assert.Equal(1000, body.GetProperty("tree_size").GetInt32());
        var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(1000, receipts.Count);
        Assert.All(receipts, receipt =>
        {
            Assert.Equal(body.GetProperty("root").GetString(), receipt.GetProperty("root").GetString());
            Assert.InRange(receipt.GetProperty("proof").GetProperty("audit_path").GetArrayLength(), 1, 10);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task NotarizeBatch_OutsideOneToOneThousandItems_Returns400(int count)
    {
        var payload = Batch(Enumerable.Range(1, count).Select(i => ($"doc-{i}", $"0x{i:x64}")).ToArray());

        var (status, body) = await PostAsync(_function.RunBatchAsync, payload);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("items must contain from 1 to 1000 documents.", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeBatch_InvalidItem_Returns400NamingTheItem()
    {
        var (status, body) = await PostAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashHex), ("b.pdf", "abc")));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.StartsWith("items[1].document_hash must be a 32-byte digest", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task EitherConfiguredKey_IsAccepted_WithoutATurnstileToken()
    {
        var (first, _) = await FunctionHttp.PostJsonAsync(
            _function.RunAsync, Single("a.pdf", AncorhashHex), ("X-Api-Key", TestApiKeys.Key));
        var (second, _) = await FunctionHttp.PostJsonAsync(
            _function.RunAsync, Single("b.pdf", OtherHex), ("X-Api-Key", TestApiKeys.OtherKey));

        Assert.Equal(StatusCodes.Status200OK, first);
        Assert.Equal(StatusCodes.Status200OK, second);
    }

    [Theory]
    // Nessun header, header vuoto, chiave sconosciuta.
    [InlineData("X-Api-Key")]
    [InlineData("X-Api-Key", "")]
    [InlineData("X-Api-Key", "ahk_0000000000000000000000000000000000000000000000000000000000000000")]
    // L'hash configurato al posto della chiave.
    [InlineData("X-Api-Key", TestApiKeys.Hash)]
    // Due chiavi valide nella stessa richiesta.
    [InlineData("X-Api-Key", TestApiKeys.Key, TestApiKeys.OtherKey)]
    // Una chiave valida, ma in un altro header.
    [InlineData("Authorization", "Bearer " + TestApiKeys.Key)]
    public async Task WithoutExactlyOneValidApiKey_BothEndpointsReturn401_BeforeTouchingTheChain(
        string headerName, params string[] values)
    {
        var headers = values.Select(value => (headerName, value)).ToArray();

        var (single, singleBody) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Single("a.pdf", AncorhashHex), headers);
        var (batch, _) = await FunctionHttp.PostJsonAsync(_function.RunBatchAsync, Batch(("a.pdf", AncorhashHex)), headers);

        Assert.Equal(StatusCodes.Status401Unauthorized, single);
        Assert.Equal(StatusCodes.Status401Unauthorized, batch);
        Assert.Equal(
            "Missing or invalid API key: send it in the X-Api-Key header.",
            singleBody.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task WithoutAnApiKey_TheBodyIsNotEvenRead()
    {
        var (status, _) = await FunctionHttp.PostRawAsync(_function.RunAsync, "{ not json", "text/plain");

        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task OverTheLimitOfAKey_Returns429WithRetryAfter_WhileOtherKeysGoOn()
    {
        var function = CreateFunction(requestsPerMinutePerKey: 2);
        // Le richieste respinte con 401 non consumano il limite di nessuna chiave.
        await FunctionHttp.PostJsonAsync(function.RunAsync, Single("x.pdf", AncorhashHex), ("X-Api-Key", "sbagliata"));

        var first = await FunctionHttp.PostJsonAsync(function.RunAsync, Single("a.pdf", AncorhashHex), TestApiKeys.Header);
        var second = await FunctionHttp.PostJsonAsync(function.RunBatchAsync, Batch(("b.pdf", OtherHex)), TestApiKeys.Header);
        var third = await FunctionHttp.PostJsonAsync(function.RunAsync, Single("a.pdf", AncorhashHex), TestApiKeys.Header);
        var otherKey = await FunctionHttp.PostJsonAsync(
            function.RunAsync, Single("a.pdf", AncorhashHex), ("X-Api-Key", TestApiKeys.OtherKey));

        Assert.Equal(StatusCodes.Status200OK, first.Status);
        Assert.Equal(StatusCodes.Status200OK, second.Status);
        Assert.Equal(StatusCodes.Status429TooManyRequests, third.Status);
        Assert.InRange(int.Parse(third.Headers.RetryAfter.ToString()), 1, 60);
        Assert.Equal(
            "Too many requests with this API key. Try again after the number of seconds in Retry-After.",
            third.Body.GetProperty("detail").GetString());
        Assert.Equal(StatusCodes.Status200OK, otherKey.Status);
        Assert.Equal(3, _relayer.Calls.Count);
    }

    [Fact]
    public async Task TheApiKeyNeverReachesTheLogs_NotEvenInPart_OnlyTheIdFromItsHash()
    {
        var function = CreateFunction(requestsPerMinutePerKey: 1);
        // Una chiave quasi giusta: un frammento della vera finirebbe nei log con lei.
        var nearMiss = TestApiKeys.Key[..^1] + (TestApiKeys.Key[^1] == '0' ? '1' : '0');

        await FunctionHttp.PostJsonAsync(function.RunAsync, Single("a.pdf", AncorhashHex), TestApiKeys.Header);
        await FunctionHttp.PostJsonAsync(function.RunAsync, Single("a.pdf", AncorhashHex), TestApiKeys.Header);
        await FunctionHttp.PostJsonAsync(function.RunAsync, Single("a.pdf", AncorhashHex), ("X-Api-Key", nearMiss));
        _relayer.Failure = new BlockchainTransactionException("insufficient funds for gas");
        await FunctionHttp.PostJsonAsync(
            function.RunBatchAsync, Batch(("b.pdf", OtherHex)), ("X-Api-Key", TestApiKeys.OtherKey));

        var logs = _logs.Text;
        Assert.Contains(TestApiKeys.Id, logs);
        Assert.Contains("rate limit superato", logs);
        Assert.Contains("non valida", logs);
        foreach (var key in new[] { TestApiKeys.Key, nearMiss, TestApiKeys.OtherKey })
        {
            // Nessun frammento di 8 caratteri, quanti ne ha l'identificativo.
            for (var start = 0; start + 8 <= key.Length; start++)
            {
                Assert.DoesNotContain(key.Substring(start, 8), logs);
            }
        }
    }

    /// <param name="requestsPerMinutePerKey">Il limite di richieste al minuto per chiave API.</param>
    /// <param name="relayer">Un altro registry finto al posto di quello del test.</param>
    private NotarizeFunction CreateFunction(int requestsPerMinutePerKey, FakeRegistryRelayer? relayer = null)
    {
        var options = Options.Create(new BlockchainOptions
        {
            RegistryAddress = FakeRegistryRelayer.Registry,
            Networks =
            {
                [ChainId] = new NetworkConfig
                {
                    RpcUrl = "https://sepolia.example.org",
                    ExplorerUrl = "https://sepolia.etherscan.io/",
                    IsTestnet = true,
                },
            },
        });

        return new NotarizeFunction(
            new NotarizationService(relayer ?? _relayer, _logs.For<NotarizationService>()),
            TestApiKeys.Gate(requestsPerMinutePerKey, _logs.For<ApiKeyGate>()),
            options,
            _logs.For<NotarizeFunction>());
    }

    private static Task<FunctionResponse> PostAsync(
        Func<HttpRequest, CancellationToken, Task<IActionResult>> function, object payload) =>
        FunctionHttp.PostJsonAsync(function, payload, TestApiKeys.Header);

    private static object Single(string documentId, string documentHash) => new
    {
        document_id = documentId,
        document_hash = documentHash,
        chain_id = ChainId,
    };

    private static object Batch(params (string DocumentId, string DocumentHash)[] items) => new
    {
        items = items.Select(item => new { document_id = item.DocumentId, document_hash = item.DocumentHash }),
        chain_id = ChainId,
    };

    private static object Batch(IEnumerable<RunOutput> outputs) =>
        Batch(outputs.Select(output => (output.DocumentId, output.Digest)).ToArray());

    /// <summary>La prova di un output dell'appendice B, campo per campo.</summary>
    private static void AssertProof(RunOutput output, JsonElement proof)
    {
        Assert.Equal(["algorithm", "leaf_index", "tree_size", "audit_path"], Names(proof));
        Assert.Equal("rfc9162-sha256", proof.GetProperty("algorithm").GetString());
        Assert.Equal(output.LeafIndex, proof.GetProperty("leaf_index").GetInt32());
        Assert.Equal(RunOfThreeOutputs.TreeSize, proof.GetProperty("tree_size").GetInt32());
        Assert.Equal(
            output.AuditPath,
            proof.GetProperty("audit_path").EnumerateArray().Select(element => element.GetString()));
    }

    /// <summary>I nomi dei campi di un oggetto JSON, nell'ordine in cui sono scritti.</summary>
    private static string[] Names(JsonElement json) =>
        json.EnumerateObject().Select(property => property.Name).ToArray();

    /// <summary>Un hash nella forma canonica dei digest.</summary>
    private static string Hex(byte[] hash) => "0x" + Convert.ToHexStringLower(hash);

    /// <summary>Un body la cui lettura fallisce, come su una connessione caduta a metà richiesta.</summary>
    private sealed class BrokenBody : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw Failure();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw Failure();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw Failure();

        private static IOException Failure() => new("Connection reset by peer 10.0.0.5:44321");
    }
}
