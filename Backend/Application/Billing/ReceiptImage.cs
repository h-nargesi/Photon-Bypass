namespace PhotonBypass.Application.Billing;

/// <summary>
/// Content type of a stored receipt image, derived from its magic bytes
/// (Docs/15 review phase, D8): the upload-time declared type is not stored,
/// and the admin browser needs the right type to render the blob.
/// </summary>
public static class ReceiptImage
{
    public const string FallbackContentType = "application/octet-stream";

    public static string Sniff(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return "image/jpeg";

        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";

        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";

        return FallbackContentType;
    }
}
