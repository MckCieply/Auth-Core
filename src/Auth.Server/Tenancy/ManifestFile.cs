using System.Text;

namespace Auth.Server.Tenancy;

/// <summary>Why a manifest file gave no manifest: the file could not be had, or its content is not a manifest.</summary>
public enum ManifestReadFailure
{
    None,
    Unreadable,
    Invalid,
}

public readonly record struct ManifestFileResult(Manifest? Manifest, string? Error, ManifestReadFailure Failure);

/// <summary>
/// The one reader of a manifest file (spec 0014, validate-manifest), used by the activator and by <c>validate-manifest</c>, so that
/// the reasons the two give cannot drift apart.
/// </summary>
public static class ManifestFile
{
    public static async Task<ManifestFileResult> ReadAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            if (!new FileInfo(path).Exists)
            {
                return new ManifestFileResult(null, "the file does not exist", ManifestReadFailure.Unreadable);
            }

            // A bounded read, not a size check followed by a read: a file that grows, or one that reports no length (a device),
            // never gives more than MaxBytes + 1 bytes to hold.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
            if (!stream.CanSeek)
            {
                return new ManifestFileResult(null, "the path is not a regular file", ManifestReadFailure.Unreadable);
            }

            var buffer = new byte[ManifestParser.MaxBytes + 1];
            var length = 0;
            while (length < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            if (length > ManifestParser.MaxBytes)
            {
                return new ManifestFileResult(null, $"the file is larger than {ManifestParser.MaxBytes} bytes", ManifestReadFailure.Invalid);
            }

            // File.ReadAllTextAsync dropped a UTF-8 byte order mark; reading bytes keeps it, so it is skipped here.
            var start = length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF ? 3 : 0;
            var parsed = ManifestParser.Parse(Encoding.UTF8.GetString(buffer, start, length - start));
            return parsed.Manifest is { } manifest
                ? new ManifestFileResult(manifest, null, ManifestReadFailure.None)
                : new ManifestFileResult(null, parsed.Error ?? "the manifest is not valid", ManifestReadFailure.Invalid);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new ManifestFileResult(null, $"the file cannot be read ({exception.GetType().Name})", ManifestReadFailure.Unreadable);
        }
    }
}
