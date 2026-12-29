namespace SigXorQuickLook.Shell;

/// <summary>限长视图流：底层流的 [Position, Position+length) 窗口，供 Range 响应使用。</summary>
internal sealed class RangeStream : Stream
{
    private readonly Stream _underlying;
    private readonly long _length;
    private long _remaining;

    public RangeStream(Stream underlying, long length)
    {
        _underlying = underlying;
        _length = length;
        _remaining = length;
    }

    public override bool CanRead => _underlying.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _length - _remaining;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_remaining <= 0) return 0;
        int toRead = (int)Math.Min(count, _remaining);
        int read = _underlying.Read(buffer, offset, toRead);
        _remaining -= read;
        return read;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _underlying.Dispose();
        base.Dispose(disposing);
    }
}
