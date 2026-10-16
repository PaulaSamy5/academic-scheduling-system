using Npgsql;

namespace CourseScheduling.Api.Common;

public static class ConnectionStrings
{
    /// <summary>
    /// Turns a platform-style <c>postgresql://user:password@host:port/database</c> URL into an Npgsql connection string, or null when
    /// no URL is given. The password is URL-decoded; nothing here is logged.
    /// </summary>
    public static string? FromDatabaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("postgres" or "postgresql"))
        {
            throw new InvalidOperationException("DATABASE_URL must look like postgresql://user:password@host:port/database.");
        }

        var credentials = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(credentials[0]),
            Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : null,
        };

        // Hosted databases usually require TLS and say so in the URL (?sslmode=require, ?channel_binding=require).
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (query["sslmode"] is { Length: > 0 } sslMode && Enum.TryParse<SslMode>(sslMode.Replace("-", string.Empty), ignoreCase: true, out var ssl))
        {
            builder.SslMode = ssl;
        }

        if (query["channel_binding"] is { Length: > 0 } binding && Enum.TryParse<ChannelBinding>(binding, ignoreCase: true, out var channel))
        {
            builder.ChannelBinding = channel;
        }

        return builder.ConnectionString;
    }
}
