namespace Ancorhash.Tests;

/// <summary>
/// Vettore di test di docs/tasks/01-relayer-registry.md: lo SHA-256 della
/// stringa ASCII "ancorhash", in esadecimale e in Base64.
/// </summary>
internal static class TestVectors
{
    public const string AncorhashHex = "0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1";
    public const string AncorhashBase64 = "EP0rt3iqDIabIDrdQqO+wH505CgVM4i4DbNAqd9HRNE=";

    /// <summary>
    /// Appendice C di docs/tasks/02-merkle-roots.md: la radice dell'albero che ha per
    /// unica foglia il digest di "ancorhash", cioè <c>SHA-256(0x00 || digest)</c>.
    /// </summary>
    public const string AncorhashAloneRoot = "0x63f1b9def4bc8a8ce93aea7690061ec96ce36a7617d1634e1a3b0b57e7a0a94d";
}

/// <summary>
/// Appendice B di docs/tasks/02-merkle-roots.md: un run di tre output, con la
/// radice e le tre prove di inclusione. Le foglie sono i digest in ordine crescente
/// di byte, quindi l'ordine degli output nel run non è quello delle foglie.
/// </summary>
internal static class RunOfThreeOutputs
{
    public const string Root = "0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d";
    public const int TreeSize = 3;

    /// <summary>Gli output nell'ordine della tabella dell'appendice.</summary>
    public static readonly IReadOnlyList<RunOutput> Outputs =
    [
        new(
            "invoice-001.pdf",
            "invoice-001.pdf contents",
            "0x550c155c0bf2de10ae14412b0085913e4cc7adb020fbd09ae893844954cc62ed",
            LeafIndex: 1,
            [
                "0x8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c",
                "0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162",
            ]),
        new(
            "invoice-002.pdf",
            "invoice-002.pdf contents",
            "0x4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873",
            LeafIndex: 0,
            [
                "0xfdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98",
                "0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162",
            ]),
        new(
            "invoice-003.pdf",
            "invoice-003.pdf contents",
            "0x64f18b8c4a73377acf0b32d7545683043123182274fc02ee6d9d1ce8ecaec174",
            LeafIndex: 2,
            ["0x230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d"]),
    ];
}

/// <summary>Un output di un run di prova.</summary>
/// <param name="DocumentId">Identificativo dell'output per il chiamante.</param>
/// <param name="Content">Il contenuto: una stringa UTF-8, senza a capo.</param>
/// <param name="Digest">Lo SHA-256 del contenuto, in forma canonica.</param>
/// <param name="LeafIndex">Posizione del digest tra le foglie dell'albero.</param>
/// <param name="AuditPath">Audit path della foglia, in forma canonica.</param>
internal sealed record RunOutput(
    string DocumentId,
    string Content,
    string Digest,
    int LeafIndex,
    IReadOnlyList<string> AuditPath);
