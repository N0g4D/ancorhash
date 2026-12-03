using System.Security.Cryptography;
using System.Text;
using Ancorhash.Core.Abstractions;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Models;
using Ancorhash.Core.Services;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using static Ancorhash.Tests.TestVectors;

namespace Ancorhash.Tests.Core;

public sealed class NotarizationServiceTests
{
    private const int ChainId = FakeRegistryRelayer.ChainId;

    // I messaggi di validazione arrivano al client così come sono, nel 400: in inglese.
    private const string InvalidDigest =
        "document_hash must be a 32-byte digest: 64 hex characters (with or without the 0x prefix) or Base64. The zero digest is not allowed.";

    private const string InvalidChainId = "chain_id is required and must be a positive integer (EIP-155).";

    private readonly FakeRegistryRelayer _relayer = new();
    private readonly NotarizationService _service;

    public NotarizationServiceTests()
    {
        _service = new NotarizationService(_relayer, NullLogger<NotarizationService>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NotarizeAsync_AnchorsTheRootOfARunOfOne_TheOneOfAppendixC_NeverTheDigestItself()
    {
        var result = await _service.NotarizeAsync(
            new NotarizationCommand("fattura-42.pdf", AncorhashBase64, ChainId), Ct);

        // Al relayer arriva un solo valore, e non è il digest del client: è la radice
        // dell'albero che ha quel digest per unica foglia.
        Assert.Equal(AncorhashAloneRoot, Assert.Single(Assert.Single(_relayer.Calls)).ToString());
        Assert.Equal(1, _relayer.TransactionCount);

        Assert.Equal(ChainId, result.ChainId);
        Assert.Equal(FakeRegistryRelayer.Registry, result.RegistryAddress);
        Assert.Equal(FakeRegistryRelayer.Anchorer, result.AnchorerAddress);
        Assert.False(result.IsPending);
        Assert.Equal(AncorhashAloneRoot, result.Root.Digest.ToString());
        Assert.Equal(_relayer.BlockTime, result.Root.AnchoredAt);
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), result.Root.TransactionHash);
        Assert.False(result.Root.AlreadyAnchored);
        Assert.Equal(1, result.TreeSize);

        var document = Assert.Single(result.Documents);
        Assert.Equal("fattura-42.pdf", document.DocumentId);
        Assert.Equal(AncorhashHex, document.Digest.ToString());
        Assert.Equal(0, document.Proof.LeafIndex);
        Assert.Equal(1, document.Proof.TreeSize);
        Assert.Empty(document.Proof.AuditPath);
    }

    [Fact]
    public async Task NotarizeAsync_SameDocumentTwice_SucceedsBothTimes_WithTheOriginalTimeAndOneTransaction()
    {
        var first = await _service.NotarizeAsync(new NotarizationCommand("a.pdf", AncorhashHex, ChainId), Ct);
        _relayer.BlockTime = _relayer.BlockTime.AddMinutes(5);

        // Stesso file, ma nella forma Base64 di Power Automate Desktop: è lo stesso digest.
        var second = await _service.NotarizeAsync(new NotarizationCommand("a.pdf", AncorhashBase64, ChainId), Ct);

        Assert.False(first.Root.AlreadyAnchored);
        Assert.True(second.Root.AlreadyAnchored);
        Assert.Null(second.Root.TransactionHash);
        Assert.Equal(first.Root.Digest, second.Root.Digest);
        Assert.Equal(first.Root.AnchoredAt, second.Root.AnchoredAt);
        Assert.Equal(Describe(Assert.Single(first.Documents).Proof), Describe(Assert.Single(second.Documents).Proof));
        Assert.Equal(1, _relayer.TransactionCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADigestAlone_IsTheSameRecord_AsASingleDocumentAndAsARunOfOne_WhicheverComesFirst(bool runFirst)
    {
        Task<NotarizationResult> Single() =>
            _service.NotarizeAsync(new NotarizationCommand("a.pdf", AncorhashHex, ChainId), Ct);
        Task<NotarizationResult> Run() =>
            _service.NotarizeBatchAsync(new BatchNotarizationCommand([new NotarizationItem("a.pdf", AncorhashHex)], ChainId), Ct);

        var first = await (runFirst ? Run() : Single());
        var second = await (runFirst ? Single() : Run());

        // Lo stesso valore al relayer tutte e due le volte, e una sola transazione.
        Assert.All(_relayer.Calls, call => Assert.Equal(AncorhashAloneRoot, Assert.Single(call).ToString()));
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.False(first.Root.AlreadyAnchored);
        Assert.True(second.Root.AlreadyAnchored);
        Assert.Equal(first.Root.AnchoredAt, second.Root.AnchoredAt);
        Assert.Equal(first.TreeSize, second.TreeSize);
        Assert.Equal(Describe(Assert.Single(first.Documents).Proof), Describe(Assert.Single(second.Documents).Proof));
    }

    [Theory]
    [InlineData(null, AncorhashHex, ChainId, "document_id is required.")]
    [InlineData(" ", AncorhashHex, ChainId, "document_id is required.")]
    [InlineData("a.pdf", null, ChainId, InvalidDigest)]
    [InlineData("a.pdf", "abc", ChainId, InvalidDigest)]
    [InlineData("a.pdf", "0xd8dA6BF26964aF9D7eEd9e03E53415D37aA96045", ChainId, InvalidDigest)]
    [InlineData("a.pdf", "0x0000000000000000000000000000000000000000000000000000000000000000", ChainId, InvalidDigest)]
    [InlineData("a.pdf", AncorhashHex, 0, InvalidChainId)]
    [InlineData("a.pdf", AncorhashHex, -1, InvalidChainId)]
    public async Task NotarizeAsync_RejectsInvalidCommands_BeforeReachingTheRelayer(
        string? documentId, string? documentHash, int chainId, string expectedMessage)
    {
        var command = new NotarizationCommand(documentId!, documentHash!, chainId);

        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeAsync(command, Ct));

        Assert.Equal(expectedMessage, ex.Message);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeAsync_AcceptsADocumentIdOf256Characters_AndRejectsOneOf257_BeforeReachingTheRelayer()
    {
        Assert.Equal(256, NotarizationService.MaxDocumentIdLength);
        var longest = new string('a', 256);

        var result = await _service.NotarizeAsync(new NotarizationCommand(longest, AncorhashHex, ChainId), Ct);
        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeAsync(new NotarizationCommand(longest + "a", AncorhashHex, ChainId), Ct));

        Assert.Equal(longest, Assert.Single(result.Documents).DocumentId);
        Assert.Equal("document_id must be at most 256 characters.", ex.Message);
        Assert.Single(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeBatchAsync_RejectsADocumentIdOf257Characters_NamingTheItem()
    {
        var command = new BatchNotarizationCommand(
            [new NotarizationItem(new string('a', 256), AncorhashHex), new NotarizationItem(new string('b', 257), AncorhashHex)],
            ChainId);

        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeBatchAsync(command, Ct));

        Assert.Equal("items[1].document_id must be at most 256 characters.", ex.Message);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public void TheDigestsOfTheRunOfAppendixB_AreTheSha256OfItsOutputs()
    {
        Assert.All(RunOfThreeOutputs.Outputs, output => Assert.Equal(
            output.Digest,
            "0x" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(output.Content)))));
    }

    [Fact]
    public async Task NotarizeBatchAsync_AnchorsOnlyTheRoot_AndProvesEveryOutputOfTheRunOfAppendixB()
    {
        var result = await _service.NotarizeBatchAsync(Run(RunOfThreeOutputs.Outputs), Ct);

        // Al relayer arriva un solo digest, la radice: nessuno dei digest degli output.
        Assert.Equal(RunOfThreeOutputs.Root, Assert.Single(Assert.Single(_relayer.Calls)).ToString());
        Assert.Equal(1, _relayer.TransactionCount);

        Assert.Equal(ChainId, result.ChainId);
        Assert.Equal(FakeRegistryRelayer.Registry, result.RegistryAddress);
        Assert.Equal(FakeRegistryRelayer.Anchorer, result.AnchorerAddress);
        Assert.False(result.IsPending);
        Assert.Equal(RunOfThreeOutputs.Root, result.Root.Digest.ToString());
        Assert.Equal(_relayer.BlockTime, result.Root.AnchoredAt);
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), result.Root.TransactionHash);
        Assert.False(result.Root.AlreadyAnchored);
        Assert.Equal(RunOfThreeOutputs.TreeSize, result.TreeSize);

        // Un documento per output, nell'ordine della richiesta e non in quello delle foglie.
        AssertProvesTheRunOfAppendixB(result);
    }

    [Fact]
    public async Task NotarizeBatchAsync_OfOneDigest_AnchorsTheRootOfAppendixC_NotTheDigestItself()
    {
        var command = new BatchNotarizationCommand([new NotarizationItem("a.pdf", AncorhashBase64)], ChainId);

        var result = await _service.NotarizeBatchAsync(command, Ct);

        Assert.Equal(AncorhashAloneRoot, Assert.Single(Assert.Single(_relayer.Calls)).ToString());
        Assert.Equal(AncorhashAloneRoot, result.Root.Digest.ToString());
        Assert.Equal(1, result.TreeSize);
        var document = Assert.Single(result.Documents);
        Assert.Equal("a.pdf", document.DocumentId);
        Assert.Equal(AncorhashHex, document.Digest.ToString());
        Assert.Equal(0, document.Proof.LeafIndex);
        Assert.Equal(1, document.Proof.TreeSize);
        Assert.Empty(document.Proof.AuditPath);
    }

    [Fact]
    public async Task NotarizeBatchAsync_SameSetInAnotherOrderOrWithDuplicates_GivesTheSameRootAndTheSameReceipts_InOneTransaction()
    {
        var (first, second, third) = (RunOfThreeOutputs.Outputs[0], RunOfThreeOutputs.Outputs[1], RunOfThreeOutputs.Outputs[2]);
        var original = await _service.NotarizeBatchAsync(Run([first, second, third]), Ct);
        _relayer.BlockTime = _relayer.BlockTime.AddMinutes(5);

        var reordered = await _service.NotarizeBatchAsync(Run([third, first, second]), Ct);
        // Con dei duplicati: uno con un altro document_id e nella forma Base64, uno identico.
        var withDuplicates = await _service.NotarizeBatchAsync(
            new BatchNotarizationCommand(
                [
                    new NotarizationItem(second.DocumentId, second.Digest),
                    new NotarizationItem(first.DocumentId, first.Digest),
                    new NotarizationItem("copia-della-001.pdf", Convert.ToBase64String(Convert.FromHexString(first.Digest[2..]))),
                    new NotarizationItem(third.DocumentId, third.Digest),
                    new NotarizationItem(second.DocumentId, second.Digest),
                ],
                ChainId),
            Ct);

        // Sempre la stessa radice al relayer, e una sola transazione: la prima.
        Assert.Equal(3, _relayer.Calls.Count);
        Assert.All(_relayer.Calls, call => Assert.Equal(RunOfThreeOutputs.Root, Assert.Single(call).ToString()));
        Assert.Equal(1, _relayer.TransactionCount);

        foreach (var retry in new[] { reordered, withDuplicates })
        {
            Assert.Equal(original.Root.Digest, retry.Root.Digest);
            Assert.True(retry.Root.AlreadyAnchored);
            Assert.Null(retry.Root.TransactionHash);
            Assert.Equal(original.Root.AnchoredAt, retry.Root.AnchoredAt);
            Assert.Equal(original.TreeSize, retry.TreeSize);

            // Ogni digest ha la prova che aveva nel run originale.
            Assert.All(retry.Documents, document => Assert.Equal(
                Describe(original.Documents.First(other => other.Digest == document.Digest).Proof),
                Describe(document.Proof)));
        }

        // Le ricevute seguono l'ordine della richiesta, e ognuna tiene il suo document_id.
        Assert.Equal(
            [third.DocumentId, first.DocumentId, second.DocumentId],
            reordered.Documents.Select(document => document.DocumentId));
        Assert.Equal(
            [second.DocumentId, first.DocumentId, "copia-della-001.pdf", third.DocumentId, second.DocumentId],
            withDuplicates.Documents.Select(document => document.DocumentId));
        Assert.Equal(
            [second.Digest, first.Digest, first.Digest, third.Digest, second.Digest],
            withDuplicates.Documents.Select(document => document.Digest.ToString()));
    }

    [Fact]
    public async Task NotarizeBatchAsync_AcceptsOneThousandItems_UnderOneRoot_WithAuditPathsOfTenHashesAtMost()
    {
        Assert.Equal(1000, NotarizationService.MaxBatchSize);

        // Dal digest più grande al più piccolo: l'ordine delle foglie è l'inverso.
        var items = Enumerable.Range(1, NotarizationService.MaxBatchSize)
            .Reverse()
            .Select(i => new NotarizationItem($"doc-{i}", $"0x{i:x64}"))
            .ToList();

        var result = await _service.NotarizeBatchAsync(new BatchNotarizationCommand(items, ChainId), Ct);

        Assert.Single(Assert.Single(_relayer.Calls));
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.Equal(NotarizationService.MaxBatchSize, result.TreeSize);
        Assert.Equal(items.Select(item => item.DocumentId), result.Documents.Select(document => document.DocumentId));
        Assert.Equal(
            Enumerable.Range(0, NotarizationService.MaxBatchSize).Reverse(),
            result.Documents.Select(document => document.Proof.LeafIndex));
        Assert.Equal(10, result.Documents.Max(document => document.Proof.AuditPath.Count));
        Assert.All(result.Documents, document => Assert.True(
            MerkleTree.Verify(document.Digest.ToArray(), document.Proof, result.Root.Digest.ToArray())));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(NotarizationService.MaxBatchSize + 1)]
    public async Task NotarizeBatchAsync_RejectsEmptyOrOversizedRuns(int count)
    {
        var items = Enumerable.Range(1, count)
            .Select(i => new NotarizationItem($"doc-{i}", $"0x{i:x64}"))
            .ToList();

        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeBatchAsync(new BatchNotarizationCommand(items, ChainId), Ct));

        Assert.Equal("items must contain from 1 to 1000 documents.", ex.Message);
        Assert.Empty(_relayer.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task NotarizeBatchAsync_RejectsAnInvalidChainId_BeforeReachingTheRelayer(int chainId)
    {
        var command = new BatchNotarizationCommand([new NotarizationItem("a.pdf", AncorhashHex)], chainId);

        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeBatchAsync(command, Ct));

        Assert.Equal(InvalidChainId, ex.Message);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeBatchAsync_NamesTheInvalidItem()
    {
        var command = new BatchNotarizationCommand(
            [new NotarizationItem("a.pdf", AncorhashHex), new NotarizationItem("b.pdf", "abc")],
            ChainId);

        var ex = await Assert.ThrowsAsync<NotarizationValidationException>(
            () => _service.NotarizeBatchAsync(command, Ct));

        Assert.Equal("items[1]." + InvalidDigest, ex.Message);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task NotarizeAsync_ReportsPendingTransactions()
    {
        _relayer.LeaveTransactionsPending = true;

        var result = await _service.NotarizeAsync(new NotarizationCommand("a.pdf", AncorhashHex, ChainId), Ct);

        Assert.True(result.IsPending);
        Assert.Equal(AncorhashAloneRoot, result.Root.Digest.ToString());
        Assert.Null(result.Root.AnchoredAt);
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), result.Root.TransactionHash);
        Assert.False(result.Root.AlreadyAnchored);

        // La prova è già quella definitiva: manca solo l'orario.
        Assert.Empty(Assert.Single(result.Documents).Proof.AuditPath);
    }

    [Fact]
    public async Task NotarizeBatchAsync_WhenTheReceiptIsLate_ReportsThePendingRoot_WithTheProofsAlreadyFinal()
    {
        _relayer.LeaveTransactionsPending = true;

        var result = await _service.NotarizeBatchAsync(Run(RunOfThreeOutputs.Outputs), Ct);

        Assert.True(result.IsPending);
        Assert.Equal(RunOfThreeOutputs.Root, result.Root.Digest.ToString());
        Assert.Null(result.Root.AnchoredAt);
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), result.Root.TransactionHash);
        Assert.False(result.Root.AlreadyAnchored);
        AssertProvesTheRunOfAppendixB(result);
    }

    [Fact]
    public async Task WhenTheRelayerAnswersForAnotherDigest_BothCommandsFail_InsteadOfIssuingReceipts()
    {
        // Le ricevute direbbero ancorata una radice di cui il relayer non ha dato
        // l'esito. Qui risponde per il digest del client, quello che non va ancorato.
        Assert.True(Digest.TryParse(AncorhashHex, out var another));
        var service = new NotarizationService(
            new AnsweringForAnotherDigest(another), NullLogger<NotarizationService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.NotarizeAsync(new NotarizationCommand("a.pdf", AncorhashHex, ChainId), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.NotarizeBatchAsync(Run(RunOfThreeOutputs.Outputs), Ct));
    }

    private static BatchNotarizationCommand Run(IEnumerable<RunOutput> outputs) => new(
        outputs.Select(output => new NotarizationItem(output.DocumentId, output.Digest)).ToList(),
        ChainId);

    private static void AssertProvesTheRunOfAppendixB(NotarizationResult result)
    {
        Assert.Equal(RunOfThreeOutputs.Outputs.Count, result.Documents.Count);
        foreach (var (output, document) in RunOfThreeOutputs.Outputs.Zip(result.Documents))
        {
            Assert.Equal(output.DocumentId, document.DocumentId);
            Assert.Equal(output.Digest, document.Digest.ToString());
            Assert.Equal(output.LeafIndex, document.Proof.LeafIndex);
            Assert.Equal(RunOfThreeOutputs.TreeSize, document.Proof.TreeSize);
            Assert.Equal(output.AuditPath, document.Proof.AuditPath.Select(Hex));
        }
    }

    /// <summary>Una prova in una riga, per confrontarne due: indice, dimensione e audit path.</summary>
    private static string Describe(MerkleProof proof) =>
        $"{proof.LeafIndex}/{proof.TreeSize}: {string.Join(", ", proof.AuditPath.Select(Hex))}";

    private static string Hex(ReadOnlyMemory<byte> hash) => "0x" + Convert.ToHexStringLower(hash.Span);

    /// <summary>Relayer che rompe la sua promessa: dà l'esito di un digest diverso da quello chiesto.</summary>
    private sealed class AnsweringForAnotherDigest(Digest another) : IBlockchainRelayer
    {
        public Task<AnchoringOutcome> AnchorAsync(
            int chainId,
            IReadOnlyList<Digest> digests,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnchoringOutcome(
                chainId,
                FakeRegistryRelayer.Registry,
                FakeRegistryRelayer.Anchorer,
                [AnchoringResult.AlreadyAnchoredAt(another, DateTimeOffset.UnixEpoch)]));

        public Task<decimal> EstimateFiatCostAsync(int chainId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0m);
    }
}
