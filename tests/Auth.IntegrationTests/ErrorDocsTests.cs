using System.Text.RegularExpressions;
using Auth.Server.Api;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, B4 and criterion 10: the error page has one section per catalog code, each with its four lines.</summary>
public sealed class ErrorDocsTests
{
    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    /// <summary>The <c>### </c> sections of the page in file order: the heading text and the non-empty lines up to the next heading.</summary>
    internal static IReadOnlyList<(string Code, string[] Lines)> Sections()
    {
        var text = File.ReadAllText(RepositoryFile("docs/integration/errors.md")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var sections = new List<(string, string[])>();
        foreach (var part in Regex.Split(text, "^### ", RegexOptions.Multiline).Skip(1))
        {
            var end = part.IndexOf('\n', StringComparison.Ordinal);
            var heading = (end < 0 ? part : part[..end]).Trim();
            var body = end < 0 ? "" : part[(end + 1)..];
            var next = Regex.Match(body, "^#{1,6} ", RegexOptions.Multiline);   // a later ## heading ends the section too
            if (next.Success)
            {
                body = body[..next.Index];
            }

            sections.Add((heading, body.Split('\n').Where(l => l.Length > 0).ToArray()));
        }

        return sections;
    }

    [Fact]
    public void Every_catalog_code_has_exactly_one_section_in_alphabetical_order_and_no_other_section_exists()
    {
        var headings = Sections().Select(s => s.Code).ToList();
        Assert.Equal(ErrorCatalog.Codes.Keys.Order(StringComparer.Ordinal), headings);   // names a missing, extra, doubled or misplaced code
    }

    [Fact]
    public void Every_section_has_its_Status_Cause_Fix_and_Since_lines()
    {
        foreach (var (code, lines) in Sections())
        {
            foreach (var prefix in new[] { "Status: ", "Cause: ", "Fix: ", "Since: " })
            {
                Assert.True(lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal)) == 1, $"{code}: one line starting '{prefix}'");
            }

            Assert.Matches(@"^Since: \d+\.\d+\.\d+$", lines.Single(l => l.StartsWith("Since: ", StringComparison.Ordinal)));
            foreach (var changed in lines.Where(l => l.StartsWith("Changed: ", StringComparison.Ordinal)))
            {
                Assert.Matches(@"^Changed: \d+\.\d+\.\d+: \S", changed);
            }
        }
    }

    [Fact]
    public void Status_names_exactly_the_catalog_statuses()
    {
        foreach (var (code, lines) in Sections())
        {
            var statuses = ErrorCatalog.Codes[code];
            var expected = statuses.Count == 0
                ? "Status: none (provider callback fragment)"
                : "Status: " + string.Join(", ", statuses);
            Assert.Equal(expected, lines.Single(l => l.StartsWith("Status: ", StringComparison.Ordinal)));
        }
    }
}
