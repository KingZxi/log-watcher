using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>A key as it's shown in lists. The key itself can't be recovered.</summary>
public sealed record ApiKeyInfo(int Id, string Source, DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt);

/// <summary>
/// Creates, checks and revokes the keys that apps use to send logs.
/// </summary>
public sealed partial class ApiKeyStore(NpgsqlDataSource dataSource)
{
    // Makes a leaked key easy to recognise in a config file or a log
    private const string Prefix = "lw_";

    public static bool IsValidSource(string source) => SourcePattern().IsMatch(source);

    /// <summary>Creates a key for an app.</summary>
    /// <returns>The new key. This is the only time it's available, because only its hash is stored.</returns>
    public async Task<(int Id, string Key)> CreateAsync(string source, CancellationToken cancellationToken = default)
    {
        if (!IsValidSource(source))
        {
            throw new ArgumentException($"'{source}' isn't a valid source name.", nameof(source));
        }

        var key = Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

        await using var command = dataSource.CreateCommand(
            "insert into api_keys (source, key_hash) values ($1, $2) returning id");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = source });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Hash(key) });

        var id = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        return (id, key);
    }

    /// <summary>Checks a key that came with a request.</summary>
    /// <returns>The source that the key belongs to, or null if it's unknown or revoked.</returns>
    public async Task<string?> FindSourceAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "select source from api_keys where key_hash = $1 and revoked_at is null");
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Hash(key) });

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>Stops a key from working. It stays in the list, so there's a record of it.</summary>
    /// <returns>False if there's no active key with that id.</returns>
    public async Task<bool> RevokeAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "update api_keys set revoked_at = now() where id = $1 and revoked_at is null");
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = id });

        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<ApiKeyInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "select id, source, created_at, revoked_at from api_keys order by id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var keys = new List<ApiKeyInfo>();
        while (await reader.ReadAsync(cancellationToken))
        {
            keys.Add(new ApiKeyInfo(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return keys;
    }

    // A slow password hash isn't needed here. Those protect short secrets that can be guessed,
    // and nobody can guess 32 random bytes.
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{0,63}\z")]
    private static partial Regex SourcePattern();
}
