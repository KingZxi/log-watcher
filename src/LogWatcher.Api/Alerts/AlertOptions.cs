using LogWatcher.Storage;

namespace LogWatcher.Api.Alerts;

/// <summary>What to watch for: the <c>Alerts</c> section of the settings.</summary>
public sealed class AlertOptions
{
    /// <summary>Apps that should always be logging something.</summary>
    public IList<QuietOptions> Quiet { get; init; } = [];

    /// <summary>Apps that shouldn't log many errors.</summary>
    public IList<ErrorsOptions> Errors { get; init; } = [];

    /// <summary>Reads the settings.</summary>
    /// <exception cref="InvalidOperationException">There's a mistake in them.</exception>
    public static AlertOptions Read(IConfiguration configuration)
    {
        // A misspelled setting would otherwise be ignored, and the alert would never come
        var options = configuration.GetSection("Alerts")
            .Get<AlertOptions>(binder => binder.ErrorOnUnknownConfiguration = true) ?? new AlertOptions();

        foreach (var source in options.Quiet.Select(app => app.Source).Concat(options.Errors.Select(app => app.Source)))
        {
            Check(ApiKeyStore.IsValidSource(source), $"\"{source}\" isn't the name of an app.");
        }

        Check(options.Quiet.All(app => app.Minutes > 0), "Minutes has to be more than 0.");
        Check(options.Errors.All(app => app is { Minutes: > 0, Count: > 0 }), "Minutes and Count have to be more than 0.");
        Check(options.Quiet.DistinctBy(app => app.Source).Count() == options.Quiet.Count, "An app is in Quiet twice.");
        Check(options.Errors.DistinctBy(app => app.Source).Count() == options.Errors.Count, "An app is in Errors twice.");
        return options;
    }

    private static void Check(bool isRight, string mistake)
    {
        if (!isRight)
        {
            throw new InvalidOperationException($"There's a mistake in the Alerts settings. {mistake}");
        }
    }
}

/// <summary>Warns when an app hasn't logged anything for a while.</summary>
public sealed class QuietOptions
{
    /// <summary>The name of the app.</summary>
    public string Source { get; init; } = "";

    /// <summary>How long it can be quiet.</summary>
    public int Minutes { get; init; }
}

/// <summary>Warns when an app logs many errors in a short time.</summary>
public sealed class ErrorsOptions
{
    /// <summary>The name of the app.</summary>
    public string Source { get; init; } = "";

    /// <summary>How many errors are too many.</summary>
    public int Count { get; init; }

    /// <summary>How far back to count.</summary>
    public int Minutes { get; init; }
}
