namespace Auth.Server.ApiKeys;

public static class ApiKeyPaths
{
    public const string Verify = "/auth/keys/verify";

    /// <summary>The header that carries the verifier secret (spec 0020 → verify step 4).</summary>
    public const string VerifierHeader = "Auth-Core-Verifier";

    /// <summary>The verification path, without regard to case or one trailing slash, as the routing matches it.</summary>
    public static bool IsVerify(PathString path) =>
        path.Equals(Verify, StringComparison.OrdinalIgnoreCase) || path.Equals(Verify + "/", StringComparison.OrdinalIgnoreCase);
}
