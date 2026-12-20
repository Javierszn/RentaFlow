namespace RentaFlow.Application;

internal sealed class UploadContent(Stream content, FileFormat format) : IDisposable
{
    public Stream Content { get; } = content;
    public FileFormat Format { get; } = format;
    public void Dispose() => Content.Dispose();

    public static async Task<UploadContent?> ReadAsync(string fileName, long length, int maxBytes, bool allowPdf,
        Stream source, CancellationToken ct)
    {
        if (length < 1 || length > maxBytes)
            return null;
        var content = new MemoryStream((int)length);
        try
        {
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                if (content.Length + read > length)
                    return null;
                content.Write(buffer, 0, read);
            }
            if (content.Length != length ||
                DetectFormat(fileName, content.GetBuffer().AsSpan(0, (int)length), allowPdf) is not { } format)
                return null;
            content.Position = 0;
            var accepted = new UploadContent(content, format);
            content = null!;
            return accepted;
        }
        finally
        {
            content?.Dispose();
        }
    }

    private static FileFormat? DetectFormat(string fileName, ReadOnlySpan<byte> bytes, bool allowPdf)
    {
        ReadOnlySpan<byte> png = [137, 80, 78, 71, 13, 10, 26, 10];
        ReadOnlySpan<byte> jpeg = [255, 216, 255];
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" when allowPdf && bytes.StartsWith("%PDF-"u8) => FileFormat.Pdf,
            ".jpg" or ".jpeg" when bytes.StartsWith(jpeg) => FileFormat.Jpeg,
            ".png" when bytes.StartsWith(png) => FileFormat.Png,
            _ => null
        };
    }
}

