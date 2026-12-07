using System.Text;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// The one reader of a manifest file: its reasons, written out here, are the ones the command prints after its prefix. That the
/// activator uses the same reader is shown by ManifestActivationTests, whose assertions are unchanged.
/// </summary>
public sealed class ManifestFileTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("manifest-file-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Write(string text)
    {
        var path = Path.Combine(_folder.FullName, "auth.yaml");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static async Task AssertSameReasonAsync(string path, string reason, ManifestReadFailure failure, string prefix)
    {
        var read = await ManifestFile.ReadAsync(path, TestContext.Current.CancellationToken);
        var (_, _, error) = await ValidateManifestCommandTests.RunAsync(path);

        Assert.Null(read.Manifest);
        Assert.Equal(reason, read.Error);
        Assert.Equal(failure, read.Failure);
        Assert.Equal($"{prefix}: {reason}\n", error);
    }

    [Theory]
    [MemberData(nameof(ManifestReasonCases.Invalid), MemberType = typeof(ManifestReasonCases))]
    public Task Each_parser_reason_is_the_same_in_the_reader_and_the_command(string yaml, string reason) =>
        AssertSameReasonAsync(Write(yaml), reason, ManifestReadFailure.Invalid, "invalid");

    [Fact]
    public Task A_missing_file() =>
        AssertSameReasonAsync(Path.Combine(_folder.FullName, "absent.yaml"), "the file does not exist", ManifestReadFailure.Unreadable, "error");

    [Fact]
    public Task A_directory() =>
        AssertSameReasonAsync(_folder.FullName, "the file does not exist", ManifestReadFailure.Unreadable, "error");

    [Fact]
    public Task A_file_of_65537_bytes() =>
        AssertSameReasonAsync(
            Write(ManifestReasonCases.Valid + "#" + new string('x', 65_537 - ManifestReasonCases.Valid.Length - 2) + "\n"),
            "the file is larger than 65536 bytes", ManifestReadFailure.Invalid, "invalid");

    [Fact]
    public async Task A_valid_file_has_its_manifest_and_no_error()
    {
        var read = await ManifestFile.ReadAsync(Write(ManifestReasonCases.Valid), TestContext.Current.CancellationToken);

        Assert.NotNull(read.Manifest);
        Assert.Null(read.Error);
        Assert.Equal(ManifestReadFailure.None, read.Failure);
    }
}
