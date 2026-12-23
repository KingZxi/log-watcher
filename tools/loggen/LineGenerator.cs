namespace LogGen;

/// <summary>
/// Makes up the logs of a small web shop: mostly requests, now and then something going wrong.
/// </summary>
public sealed class LineGenerator(Random random)
{
    private static readonly string[] Paths = ["/", "/products", "/products/{0}", "/basket", "/orders/{0}", "/login"];
    private static readonly (string Exception, string Method)[] Errors =
    [
        ("Shop.Data.ConnectionTimeoutException: The database didn't answer within 5 seconds", "Shop.Data.OrderStore.Find()"),
        ("System.InvalidOperationException: The basket is empty", "Shop.Checkout.CheckoutService.Pay(Basket basket)"),
        ("System.Net.Http.HttpRequestException: Connection refused", "Shop.Payments.PaymentClient.Send(Payment payment)"),
    ];

    private static readonly string[] Tables = ["orders", "products", "customers", "payments"];

    /// <summary>Makes lines that are spread evenly over a period of time, oldest first.</summary>
    public IEnumerable<LogLine> Generate(int count, DateTimeOffset from, DateTimeOffset to)
    {
        var step = (to - from) / count;
        for (var i = 0; i < count; i++)
        {
            yield return Next(from + (step * i));
        }
    }

    private LogLine Next(DateTimeOffset timestamp)
    {
        var requestId = $"{random.NextInt64():x16}";
        return random.Next(10_000) switch
        {
            < 8_000 => Request(timestamp, requestId),
            < 9_300 => new LogLine(
                timestamp,
                "debug",
                $"Read {random.Next(1, 200)} rows from {Pick(Tables)} in {random.Next(1, 20)} ms",
                new Dictionary<string, object> { ["requestId"] = requestId }),
            < 9_880 => new LogLine(
                timestamp,
                "warn",
                $"Slow query: reading from {Pick(Tables)} took {random.Next(1_000, 5_000)} ms",
                new Dictionary<string, object> { ["requestId"] = requestId }),
            < 9_995 => Error(timestamp, requestId),
            _ => new LogLine(
                timestamp,
                "critical",
                $"Payment provider is unreachable, {random.Next(2, 50)} orders are waiting",
                new Dictionary<string, object> { ["provider"] = "examplepay" }),
        };
    }

    private LogLine Request(DateTimeOffset timestamp, string requestId)
    {
        var status = random.Next(100) < 97 ? 200 : 404;
        var duration = random.Next(1, 300);
        return new LogLine(
            timestamp,
            "info",
            $"GET {PickPath()} answered {status} in {duration} ms",
            new Dictionary<string, object>
            {
                ["requestId"] = requestId,
                ["statusCode"] = status,
                ["durationMs"] = duration,
            });
    }

    private LogLine Error(DateTimeOffset timestamp, string requestId)
    {
        var (exception, method) = Pick(Errors);
        return new LogLine(
            timestamp,
            "error",
            $"GET {PickPath()} failed\n{exception}\n   at {method}\n   at Shop.Program.Main(String[] args)",
            new Dictionary<string, object> { ["requestId"] = requestId, ["statusCode"] = 500 });
    }

    private string PickPath() =>
        Pick(Paths).Replace("{0}", $"{random.Next(1, 100_000)}", StringComparison.Ordinal);

    private T Pick<T>(T[] values) => values[random.Next(values.Length)];
}
