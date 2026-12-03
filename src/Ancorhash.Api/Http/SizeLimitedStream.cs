using Microsoft.AspNetCore.Http;

namespace Ancorhash.Api.Http;

/// <summary>
/// Il body di una richiesta con un tetto: appena i byte letti superano il limite la
/// lettura fallisce con una <see cref="BadHttpRequestException"/> 413, la stessa che
/// lancia Kestrel oltre il suo limite. Serve per le richieste senza Content-Length,
/// dove la lunghezza si scopre solo leggendo: così di un body troppo grande entra in
/// memoria al massimo il limite, più l'ultimo blocco letto.
/// </summary>
/// <param name="inner">Il body della richiesta. Non viene chiuso: resta della richiesta.</param>
/// <param name="limit">Byte che si possono leggere.</param>
internal sealed class SizeLimitedStream(Stream inner, long limit) : Stream
{
    private long _bytesRead;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Count(inner.Read(buffer, offset, count));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Count(int bytesRead)
    {
        _bytesRead += bytesRead;
        return _bytesRead > limit
            ? throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge)
            : bytesRead;
    }
}
