using Npgsql;

namespace PlayHub.Api.Data;

/// <summary>Turns a postgres:// URL (as Railway, Heroku and others provide it) into an Npgsql connection string.</summary>
public static class DatabaseUrl
{
    private static readonly string[] UrlVariables = ["DATABASE_URL", "DATABASE_PRIVATE_URL", "POSTGRES_URL"];
    private static readonly string[] PgVariables = ["PGHOST", "PGPORT", "PGUSER", "PGPASSWORD", "PGDATABASE"];

    /// <summary>The first database setting that is present and not empty, as an Npgsql connection string.</summary>
    public static string? Resolve(IConfiguration config)
    {
        if (config.GetConnectionString("Default") is { } cs && !string.IsNullOrWhiteSpace(cs)) return cs;
        foreach (var name in UrlVariables)
            if (config[name] is { } url && !string.IsNullOrWhiteSpace(url)) return ToNpgsql(url.Trim());
        if (string.IsNullOrWhiteSpace(config["PGHOST"])) return null;
        return new NpgsqlConnectionStringBuilder
        {
            Host = config["PGHOST"],
            Port = int.TryParse(config["PGPORT"], out var port) ? port : 5432,
            Username = config["PGUSER"],
            Password = config["PGPASSWORD"],
            Database = config["PGDATABASE"],
        }.ConnectionString;
    }

    /// <summary>Says which variables were seen (names only, never values), to make a broken deploy easy to fix.</summary>
    public static string MissingMessage(IConfiguration config)
    {
        string State(string name) => config[name] is null ? "not set" : string.IsNullOrWhiteSpace(config[name]) ? "set but EMPTY" : "set";
        var seen = string.Join(", ", UrlVariables.Concat(["PGHOST"]).Select(n => $"{n}: {State(n)}"));
        return "No database configured. Set ConnectionStrings__Default, or DATABASE_URL (on Railway: DATABASE_URL=${{Postgres.DATABASE_URL}}, "
               + "where 'Postgres' is the exact name of the database service, then apply the change). Seen: " + seen + ".";
    }

    public static string ToNpgsql(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "postgres" && uri.Scheme != "postgresql"))
            throw new InvalidOperationException("DATABASE_URL must look like postgresql://user:password@host:port/database.");
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };
        // Keep options such as ?sslmode=require.
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2) builder[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
        }
        return builder.ConnectionString;
    }
}
