using AgentHub.Api.Services;
using Shouldly;

namespace AgentHub.Api.UnitTests;

public sealed class WorkspaceServiceHelpersTests
{
    // ---------- IsValidUrl ----------

    [Theory]
    [InlineData("https://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo.git")]
    [InlineData("https://github.com/owner/repo/")]
    [InlineData("https://github.com/owner/repo.git/")]
    [InlineData("https://github.com/my-org_1.2/my.repo_name-3")]
    public void IsValidUrl_accepts_valid_github_https_urls(string url)
    {
        WorkspaceService.IsValidUrl(url).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://github.com/owner/repo")]                  // non-TLS http
    [InlineData("git://github.com/owner/repo.git")]               // git protocol
    [InlineData("file:///tmp/repo.git")]                          // local file scheme
    [InlineData("git@github.com:owner/repo.git")]                 // SSH URL
    [InlineData("https://gitlab.com/owner/repo")]                 // other host
    [InlineData("https://github.com.evil.com/owner/repo")]        // subdomain spoof
    [InlineData("https://github.com/owner")]                      // missing repo segment
    [InlineData("https://github.com/owner/repo/tree/main")]       // extra path segment
    [InlineData("https://github.com/owner/repo?tab=readme")]      // query string
    [InlineData("https://github.com/owner/repo#section")]         // fragment
    [InlineData("https://github.com/owner/../other/repo")]        // path traversal
    [InlineData("https://github.com/owner/repo;rm -rf /")]        // shell metacharacters
    [InlineData("https://github.com/owner/repo $(whoami)")]       // command substitution
    [InlineData("https://github.com/owner/repo\nhttps://evil")]   // newline injection
    public void IsValidUrl_rejects_non_https_ssh_other_hosts_and_injection_strings(string url)
    {
        WorkspaceService.IsValidUrl(url).ShouldBeFalse();
    }

    // ---------- Slugify ----------

    [Theory]
    [InlineData("Fix Login Bug", "fix-login-bug")]
    [InlineData("  Multiple   Spaces---And___Symbols!!  ", "multiple-spaces-and-symbols")]
    [InlineData("API v2.0 / OAuth2", "api-v2-0-oauth2")]
    [InlineData("---LeadingAndTrailing---", "leadingandtrailing")]
    public void Slugify_lowercases_collapses_non_alphanumerics_and_trims_hyphens(
        string input, string expected)
    {
        WorkspaceService.Slugify(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("---___---")]
    [InlineData("🚀🔥✨")]
    public void Slugify_falls_back_to_item_when_no_ascii_alphanumerics_exist(string input)
    {
        WorkspaceService.Slugify(input).ShouldBe("item");
    }

    [Fact]
    public void Slugify_caps_output_at_default_30_chars_or_custom_maxLen()
    {
        var longInput = "implement-comprehensive-integration-test-suite-for-agent-hub";

        var defaultSlug = WorkspaceService.Slugify(longInput);
        defaultSlug.Length.ShouldBe(30);
        defaultSlug.ShouldBe("implement-comprehensive-integr");

        var customSlug = WorkspaceService.Slugify(longInput, maxLen: 12);
        customSlug.Length.ShouldBe(12);
        customSlug.ShouldBe("implement-co");
    }
}