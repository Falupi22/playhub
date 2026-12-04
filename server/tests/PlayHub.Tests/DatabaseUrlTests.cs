using Npgsql;
using PlayHub.Api.Data;

namespace PlayHub.Tests;

public class DatabaseUrlTests
{
    [Fact]
    public void Railway_style_url_becomes_an_npgsql_connection_string()
    {
        var cs = new NpgsqlConnectionStringBuilder(DatabaseUrl.ToNpgsql("postgresql://play%40er:p%3Ass@db.internal:6543/playhub?sslmode=require"));
        Assert.Equal("db.internal", cs.Host);
        Assert.Equal(6543, cs.Port);
        Assert.Equal("playhub", cs.Database);
        Assert.Equal("play@er", cs.Username);
        Assert.Equal("p:ss", cs.Password);
        Assert.Equal(SslMode.Require, cs.SslMode);
    }

    [Fact]
    public void Default_port_and_bad_urls()
    {
        Assert.Equal(5432, new NpgsqlConnectionStringBuilder(DatabaseUrl.ToNpgsql("postgres://u:p@host/db")).Port);
        Assert.Throws<InvalidOperationException>(() => DatabaseUrl.ToNpgsql("Host=db;Database=x"));
        Assert.Throws<InvalidOperationException>(() => DatabaseUrl.ToNpgsql("mysql://u:p@host/db"));
    }
}
