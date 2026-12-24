using System.Globalization;
using LogWatcher.Storage;

namespace LogWatcher.Api;

/// <summary>
/// The <c>keys</c> command, which manages API keys from a terminal instead of starting the API.
/// </summary>
public sealed class KeysCommand(ApiKeyStore store, TextWriter output, TextWriter errors)
{
    private const string Usage = """
        Usage:
          keys add <source>               Create a key for an app, such as "keys add trimmer"
          keys add <source> --to <file>   Write the key to a file, unless there's one in it that works
          keys list                       Show every key, without the secret part
          keys revoke <id>                Stop a key from working
        """;

    /// <summary>Runs the command with whatever was typed after <c>keys</c>.</summary>
    /// <returns>The exit code: 0 if it worked, 1 if it didn't, 2 if the arguments are wrong.</returns>
    public async Task<int> RunAsync(string[] arguments, CancellationToken cancellationToken = default)
    {
        switch (arguments)
        {
            case ["add", var source]:
                return await AddAsync(source, file: null, cancellationToken);
            case ["add", var source, "--to", var file]:
                return await AddAsync(source, file, cancellationToken);
            case ["list"]:
                return await ListAsync(cancellationToken);
            case ["revoke", var id] when int.TryParse(id, CultureInfo.InvariantCulture, out var parsed):
                return await RevokeAsync(parsed, cancellationToken);
            default:
                await errors.WriteLineAsync(Usage);
                return 2;
        }
    }

    private async Task<int> AddAsync(string source, string? file, CancellationToken cancellationToken)
    {
        if (!ApiKeyStore.IsValidSource(source))
        {
            await errors.WriteLineAsync(
                "A source name can have up to 64 lowercase letters, numbers, dots, dashes and underscores, " +
                "and has to start with a letter or number.");
            return 2;
        }

        if (file is not null && File.Exists(file))
        {
            var existing = (await File.ReadAllTextAsync(file, cancellationToken)).Trim();
            if (await store.FindSourceAsync(existing, cancellationToken) == source)
            {
                await output.WriteLineAsync($"There's already a key for {source} in {file}.");
                return 0;
            }
        }

        var (id, key) = await store.CreateAsync(source, cancellationToken);
        if (file is not null)
        {
            await WriteSecretAsync(file, key, cancellationToken);
            await output.WriteLineAsync($"Created key {id} for {source}, and wrote it to {file}.");
            return 0;
        }

        await output.WriteLineAsync($"""
            Created key {id} for {source}:

              {key}

            Copy it now, because it can't be shown again.
            """);
        return 0;
    }

    private async Task<int> ListAsync(CancellationToken cancellationToken)
    {
        await output.WriteLineAsync($"{"ID",-5} {"SOURCE",-24} {"CREATED",-12} STATUS");
        foreach (var key in await store.ListAsync(cancellationToken))
        {
            var status = key.RevokedAt is { } revokedAt ? $"revoked {ToDay(revokedAt)}" : "active";
            await output.WriteLineAsync($"{key.Id,-5} {key.Source,-24} {ToDay(key.CreatedAt),-12} {status}");
        }

        return 0;
    }

    private async Task<int> RevokeAsync(int id, CancellationToken cancellationToken)
    {
        if (!await store.RevokeAsync(id, cancellationToken))
        {
            await errors.WriteLineAsync($"There is no active key with id {id}.");
            return 1;
        }

        await output.WriteLineAsync($"Revoked key {id}. Anything still using it can't send logs any more.");
        return 0;
    }

    // Only the user who runs this can read the file
    private static async Task WriteSecretAsync(string path, string secret, CancellationToken cancellationToken)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var writer = new StreamWriter(path, options);
        await writer.WriteLineAsync(secret.AsMemory(), cancellationToken);
    }

    private static string ToDay(DateTimeOffset value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
