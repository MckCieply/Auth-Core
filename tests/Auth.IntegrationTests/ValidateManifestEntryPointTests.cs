using System.Collections;
using System.Text;

namespace Auth.IntegrationTests;

/// <summary>
/// The wiring: the binary's entry point takes <c>validate-manifest</c> before it builds any host, so it needs no setting, no
/// connection string and no key file. It changes the environment and the console of the whole process, so it runs alone.
/// </summary>
[CollectionDefinition(nameof(ValidateManifestEntryPointTests), DisableParallelization = true)]
public sealed class ValidateManifestEntryPointGroup;

[Collection(nameof(ValidateManifestEntryPointTests))]
public sealed class ValidateManifestEntryPointTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("validate-manifest-entry-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void The_entry_point_validates_without_settings_or_a_database()
    {
        var valid = Path.Combine(_folder.FullName, "valid.yaml");
        var invalid = Path.Combine(_folder.FullName, "invalid.yaml");
        File.WriteAllText(valid, ManifestReasonCases.Valid, new UTF8Encoding(false));
        File.WriteAllText(invalid, "default_roles: {}\n", new UTF8Encoding(false));

        var saved = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Select(e => (Name: (string)e.Key, Value: (string?)e.Value))
            .Where(e => e.Name.StartsWith("Auth__", StringComparison.OrdinalIgnoreCase)
                || e.Name.StartsWith("ConnectionStrings__", StringComparison.OrdinalIgnoreCase)
                || e.Name.StartsWith("AUTH_", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var (stdout, stderr) = (Console.Out, Console.Error);
        using var output = new StringWriter();
        using var error = new StringWriter();
        try
        {
            foreach (var (name, _) in saved)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            Console.SetOut(output);
            Console.SetError(error);
            var entry = typeof(Program).Assembly.EntryPoint!;

            var up = (int)entry.Invoke(null, [new[] { "validate-manifest", valid }])!;
            var down = (int)entry.Invoke(null, [new[] { "validate-manifest", invalid }])!;

            Assert.Equal(0, up);
            Assert.Equal(1, down);
            Assert.StartsWith("valid\n", output.ToString(), StringComparison.Ordinal);
            Assert.Equal("invalid: default_roles must hold between 1 and 100 roles\n", error.ToString());
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
