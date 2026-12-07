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
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return new ManifestFileResult(null, "the file does not exist", ManifestReadFailure.Unreadable);
            }

            if (file.Length > ManifestParser.MaxBytes)
            {
                return new ManifestFileResult(null, $"the file is larger than {ManifestParser.MaxBytes} bytes", ManifestReadFailure.Invalid);
            }

            var parsed = ManifestParser.Parse(await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken));
            return parsed.Manifest is { } manifest
                ? new ManifestFileResult(manifest, null, ManifestReadFailure.None)
                : new ManifestFileResult(null, parsed.Error ?? "the manifest is not valid", ManifestReadFailure.Invalid);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ManifestFileResult(null, $"the file cannot be read ({exception.GetType().Name})", ManifestReadFailure.Unreadable);
        }
    }
}
