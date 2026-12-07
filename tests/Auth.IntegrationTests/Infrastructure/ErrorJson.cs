using Auth.Server.Api;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The exact error bodies of spec 0022 (B1): the 0.6.0 members, then <c>docs_url</c>. Every exact-body pin goes through here (M6).</summary>
public static class ErrorJson
{
    public static string Of(string code) => $$"""{"error":"{{code}}","docs_url":"{{ErrorCatalog.DocsUrl(code)}}"}""";

    public static string WithRetry(string code, int seconds) =>
        $$"""{"error":"{{code}}","retry_after_seconds":{{seconds}},"docs_url":"{{ErrorCatalog.DocsUrl(code)}}"}""";

    /// <summary><paramref name="rulesJson"/> is the JSON array as the 0.6.0 pin wrote it, for example <c>["too_short","requires_upper"]</c>.</summary>
    public static string WeakPassword(string rulesJson) =>
        $$"""{"error":"weak_password","rules":{{rulesJson}},"docs_url":"{{ErrorCatalog.DocsUrl("weak_password")}}"}""";
}
