using System.CommandLine;
using System.Diagnostics;
using System.Net.Http.Headers;
using LogGen;

var url = new Option<Uri>("--url")
{
    Description = "Where the API is",
    DefaultValueFactory = _ => new Uri("http://localhost:5164"),
};
var key = new Option<string>("--key") { Description = "The API key of the app to send logs as" };
var file = new Option<FileInfo>("--file")
{
    Description = "Write to this log file instead of sending to the API. If it's already there, only new lines are added.",
};
var lines = new Option<int>("--lines")
{
    Description = "How many lines to start with",
    DefaultValueFactory = _ => 10_000,
};
var hours = new Option<double>("--hours")
{
    Description = "How many hours back those lines go",
    DefaultValueFactory = _ => 24,
};
var rate = new Option<int>("--rate") { Description = "How many lines per second to add after that" };

var command = new RootCommand("Makes up logs for Log Watcher, to try it out or to see how fast it is.")
{
    url, key, file, lines, hours, rate,
};
command.Validators.Add(result =>
{
    if (result.GetValue(key) is null == result.GetValue(file) is null)
    {
        result.AddError("Use either --key to send logs, or --file to write them.");
    }
});
command.SetAction(async (options, cancellationToken) =>
{
    using var client = new HttpClient { BaseAddress = options.GetRequiredValue(url) };
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.GetValue(key));
    var target = options.GetValue(file);
    Func<IEnumerable<LogLine>, CancellationToken, Task> write = target is null
        ? new LogSender(client, Console.Error).SendAsync
        : new LogFileWriter(target.FullName).WriteAsync;

    // The same seed every time, so that two speed tests send the same lines
    var generator = new LineGenerator(new Random(1));

    try
    {
        var count = target is { Exists: true } ? 0 : options.GetValue(lines);
        if (count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            var stopwatch = Stopwatch.StartNew();
            await write(generator.Generate(count, now.AddHours(-options.GetValue(hours)), now), cancellationToken);
            Console.WriteLine(
                $"Made {count:N0} lines in {stopwatch.Elapsed.TotalSeconds:N1} s " +
                $"({count / stopwatch.Elapsed.TotalSeconds:N0} per second)");
        }

        if (options.GetValue(rate) is > 0 and var perSecond)
        {
            Console.WriteLine($"Adding {perSecond} lines per second. Press Ctrl+C to stop.");
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var now = DateTimeOffset.UtcNow;
                await write(generator.Generate(perSecond, now.AddSeconds(-1), now), cancellationToken);
            }
        }
    }
    catch (HttpRequestException exception)
    {
        await Console.Error.WriteLineAsync($"The API refused the logs: {exception.Message}");
        return 1;
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C is how this is meant to end
    }

    return 0;
});

return await command.Parse(args).InvokeAsync();
