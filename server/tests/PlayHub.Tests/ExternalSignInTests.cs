using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PlayHub.Tests;

/// <summary>Google sign-in switched on with placeholder credentials; no request ever reaches Google.</summary>
public sealed class GoogleSignInFactory : PlayHubFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Auth:Google:ClientId", "test-client-id");
        builder.UseSetting("Auth:Google:ClientSecret", "test-client-secret");
    }
}

public class ExternalSignInTests(GoogleSignInFactory factory) : IClassFixture<GoogleSignInFactory>
{
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task A_cancelled_google_sign_in_returns_to_the_login_page()
    {
        var response = await Client().GetAsync("/signin-google?error=access_denied&state=anything");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login?error=cancelled", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task A_callback_without_its_sign_in_cookie_returns_to_the_login_page_instead_of_an_error()
    {
        // What happens when the link was opened inside another app, or the callback page is refreshed.
        var response = await Client().GetAsync("/signin-google?code=abc&state=not-ours");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login?error=failed", response.Headers.Location?.OriginalString);
    }
}
