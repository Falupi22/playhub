using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace PlayHub.Tests;

/// <summary>The portfolio's variable names (RESEND_API_KEY, CONTACT_TO, CONTACT_FROM) switch contact emails on too.</summary>
public sealed class PortfolioStyleEmailFactory : PlayHubFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("RESEND_API_KEY", "re_test_placeholder");
        builder.UseSetting("CONTACT_TO", "owner@example.com");
        builder.UseSetting("CONTACT_FROM", "PlayHub <hello@example.com>");
    }
}

public class ContactEmailSettingsTests(PortfolioStyleEmailFactory factory) : IClassFixture<PortfolioStyleEmailFactory>
{
    [Fact]
    public async Task Portfolio_variable_names_turn_email_alerts_on()
    {
        await using var admin = await factory.LoginAsync($"Adm{Guid.NewGuid():N}"[..10], admin: true);
        var email = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/contact/email");
        Assert.True(email.GetProperty("enabled").GetBoolean());
        Assert.Equal("owner@example.com", email.GetProperty("to").GetString());
        Assert.Equal("PlayHub <hello@example.com>", email.GetProperty("from").GetString());
        Assert.Empty(email.GetProperty("missing").EnumerateArray());
    }
}
