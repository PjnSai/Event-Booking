using System.Globalization;

namespace EventBooking.Web.Security;

// The app refuses to start with an unsafe setting. A message names the setting, never its value.
public static class StartupChecks
{
    private const string FrameworkCategory = "Microsoft.AspNetCore";

    private static readonly string[] LimitKeys =
    [
        "Limits:RequestsPerMinute",
        "Limits:SearchesPerMinute",
        "Limits:RequestBodyBytes",
        "Limits:RequestTimeoutSeconds",
        "Limits:RequestHeadersTimeoutSeconds",
        "Limits:ResultsPerPage",
        "Limits:SearchTextCharacters",
    ];

    public static IReadOnlyList<string> Find(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = new List<string>();

        if (!environment.IsDevelopment() && !environment.IsProduction())
        {
            problems.Add("Environment name must be Development or Production.");
        }

        foreach (var key in LimitKeys)
        {
            // NumberStyles.None allows digits only: no sign, space or decimal point.
            if (!int.TryParse(configuration[key], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 1)
            {
                problems.Add($"{key} must be a whole number above 0.");
            }
        }

        if (environment.IsDevelopment())
        {
            // Render and Azure set these. A live site must never run in Development.
            foreach (var variable in new[] { "RENDER", "WEBSITE_SITE_NAME" })
            {
                if (!string.IsNullOrEmpty(configuration[variable]))
                {
                    problems.Add($"{variable} is set, so this is a host and the environment must not be Development.");
                }
            }
        }
        else
        {
            FindUnsafeForLive(configuration, problems);
        }

        return problems;
    }

    private static void FindUnsafeForLive(IConfiguration configuration, List<string> problems)
    {
        // ASP.NET Core reads "1" as true for DetailedErrors, so both spellings are refused.
        foreach (var key in new[] { "DetailedErrors", "ForwardedHeaders_Enabled", "ASPNETCORE_FORWARDEDHEADERS_ENABLED" })
        {
            var value = configuration[key];
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1")
            {
                problems.Add($"{key} must not be turned on outside Development.");
            }
        }

        // An empty list, such as ";", would make ASP.NET Core accept every host name.
        var hosts = (configuration["AllowedHosts"] ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (hosts.Length == 0 || hosts.Any(host => host.Contains('*') || host is "[::]" or "0.0.0.0"))
        {
            problems.Add("AllowedHosts must name the host names to answer to, with no wildcard.");
        }

        FindExtraLogging(configuration, problems);
    }

    private static void FindExtraLogging(IConfiguration configuration, List<string> problems)
    {
        // The agreed category must be set, and a narrower one such as ".Hosting" would win over it.
        var categories = configuration.GetSection("Logging:LogLevel").GetChildren()
            .Select(setting => setting.Key)
            .Where(name => name.StartsWith(FrameworkCategory, StringComparison.OrdinalIgnoreCase))
            .Append(FrameworkCategory)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var category in categories)
        {
            var key = $"Logging:LogLevel:{category}";
            if (!Enum.TryParse<LogLevel>(configuration[key], ignoreCase: true, out var level)
                || level < LogLevel.Warning)
            {
                problems.Add($"{key} must be Warning or higher, or addresses and search text get logged.");
            }
        }

        // A wildcard rule can override the agreed level and log search text, so no level makes it safe.
        foreach (var setting in configuration.GetSection("Logging:LogLevel").GetChildren())
        {
            if (setting.Key.Contains('*'))
            {
                problems.Add($"Logging:LogLevel:{setting.Key} must not be set outside Development.");
            }
        }

        // One log provider's own levels, such as Logging:Console:LogLevel, also win over the shared ones.
        foreach (var provider in configuration.GetSection("Logging").GetChildren())
        {
            if (!provider.Key.Equals("LogLevel", StringComparison.OrdinalIgnoreCase)
                && provider.GetSection("LogLevel").Exists())
            {
                problems.Add($"Logging:{provider.Key}:LogLevel must not be set outside Development.");
            }
        }
    }
}
