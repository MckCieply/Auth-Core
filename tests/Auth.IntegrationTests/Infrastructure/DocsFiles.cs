namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The repository's own files, read as they are, for the tests that pin what a document says.</summary>
internal static class DocsFiles
{
    public static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    public static string Read(string relative) =>
        File.ReadAllText(RepositoryFile(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>From the heading line to the next heading of the same level (or the end of the text).</summary>
    public static string Section(string text, string heading)
    {
        var start = text.IndexOf("\n" + heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no heading: {heading}");
        var marker = "\n" + heading[..(heading.IndexOf(' ', StringComparison.Ordinal) + 1)];
        var end = text.IndexOf(marker, start + heading.Length + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }
}
