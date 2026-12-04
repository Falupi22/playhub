using Microsoft.Extensions.Configuration;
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

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public void Resolve_prefers_the_connection_string_then_urls_then_pg_variables()
    {
        Assert.Equal("Host=a", DatabaseUrl.Resolve(Config(("ConnectionStrings:Default", "Host=a"), ("DATABASE_URL", "postgres://u:p@b/db"))));
        // An empty connection string (appsettings.json ships one) and an empty DATABASE_URL fall through.
        var fromPrivate = DatabaseUrl.Resolve(Config(("ConnectionStrings:Default", ""), ("DATABASE_URL", ""), ("DATABASE_PRIVATE_URL", "postgresql://u:p@private/db")));
        Assert.Equal("private", new NpgsqlConnectionStringBuilder(fromPrivate).Host);
        var fromPg = DatabaseUrl.Resolve(Config(("PGHOST", "pg.internal"), ("PGPORT", "6000"), ("PGUSER", "u"), ("PGPASSWORD", "p"), ("PGDATABASE", "railway")));
        var pg = new NpgsqlConnectionStringBuilder(fromPg);
        Assert.Equal(("pg.internal", 6000, "railway"), (pg.Host, pg.Port, pg.Database));
        Assert.Null(DatabaseUrl.Resolve(Config(("ConnectionStrings:Default", ""))));
    }

    [Fact]
    public void Missing_message_names_what_was_seen_without_values()
    {
        var message = DatabaseUrl.MissingMessage(Config(("DATABASE_URL", "")));
        Assert.Contains("DATABASE_URL: set but EMPTY", message);
        Assert.Contains("DATABASE_PRIVATE_URL: not set", message);
    }
}
