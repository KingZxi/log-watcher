using System.Text.Encodings.Web;
using System.Text.Json;

namespace LogGen;

/// <summary>
/// Writes lines to a log file as JSON, the way many apps do. When the file gets big it's renamed and a new one
/// is started, which gives the agent something to follow.
/// </summary>
public sealed class LogFileWriter(string path)
{
    private const long MaxFileBytes = 10 * 1024 * 1024;

    // By default even a quote or a plus is written as \u0022 or \u002B, to be safe inside a web page
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task WriteAsync(IEnumerable<LogLine> lines, CancellationToken cancellationToken)
    {
        if (File.Exists(path) && new FileInfo(path).Length > MaxFileBytes)
        {
            File.Move(path, path + ".1", overwrite: true);
        }

        await File.AppendAllLinesAsync(path, lines.Select(ToJson), cancellationToken);
    }

    private static string ToJson(LogLine line)
    {
        var fields = new Dictionary<string, object>(line.Attributes)
        {
            ["time"] = line.Timestamp,
            ["level"] = line.Level,
            ["message"] = line.Message,
        };
        return JsonSerializer.Serialize(fields, Json);
    }
}
