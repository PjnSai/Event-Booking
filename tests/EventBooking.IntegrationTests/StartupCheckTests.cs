using System.Net;
using EventBooking.Web.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace EventBooking.IntegrationTests;

// T-31: the app refuses to start with an unsafe setting. A message names the setting, never its value.
public class StartupCheckTests
{
    private const string LogLevelKey = "Logging:LogLevel:Microsoft.AspNetCore";

    private static readonly (string Key, string Value)[] Defaults =
    [
        ("AllowedHosts", "localhost;127.0.0.1"),
        (LogLevelKey, "Warning"),
        ("Limits:RequestsPerMinute", "300"),
        ("Limits:SearchesPerMinute", "30"),
        ("Limits:RequestBodyBytes", "65536"),
        ("Limits:RequestTimeoutSeconds", "10"),
        ("Limits:RequestHeadersTimeoutSeconds", "10"),
        ("Limits:ResultsPerPage", "20"),
        ("Limits:SearchTextCharacters", "100"),
    ];

    public static TheoryData<string> LimitNames =>
        [.. Defaults.Select(item => item.Key).Where(key => key.StartsWith("Limits:", StringComparison.Ordinal))];

    // A null value removes the setting.
    private static IReadOnlyList<string> Find(string environment, params (string Key, string? Value)[] changes)
    {
        var settings = Defaults.ToDictionary(item => item.Key, item => (string?)item.Value);
        foreach (var (key, value) in changes)
        {
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return StartupChecks.Find(configuration, new FakeEnvironment(environment));
    }

    private static string AssertOneAbout(IReadOnlyList<string> messages, string setting)
    {
        var message = Assert.Single(messages);
        Assert.StartsWith(setting, message, StringComparison.Ordinal);
        return message;
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void The_shipped_values_raise_nothing(string environment) => Assert.Empty(Find(environment));

    [Theory]
    [InlineData("Zq7Staging")]
    [InlineData("Zq7Test")]
    public void Any_other_environment_name_is_refused(string environment)
    {
        var message = Assert.Single(Find(environment));

        Assert.Contains("environment", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(environment, message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("RENDER")]
    [InlineData("WEBSITE_SITE_NAME")]
    public void Development_is_refused_on_a_host(string variable)
    {
        var message = Assert.Single(Find("Development", (variable, "zq7-host-value")));

        Assert.True(
            message.StartsWith(variable, StringComparison.Ordinal) ||
            message.Contains("environment", StringComparison.OrdinalIgnoreCase),
            $"The message does not say which setting is wrong: {message}");
        Assert.DoesNotContain("zq7-host-value", message, StringComparison.Ordinal);
        Assert.Empty(Find("Production", (variable, "zq7-host-value")));
    }

    [Theory]
    [MemberData(nameof(LimitNames))]
    public void Every_limit_must_be_a_whole_number_above_0(string key)
    {
        foreach (var environment in new[] { "Development", "Production" })
        {
            foreach (var bad in new[] { null, "", "0", "-7351", "2.5731", "zq7bad" })
            {
                var message = AssertOneAbout(Find(environment, (key, bad)), key);
                if (bad is "-7351" or "2.5731" or "zq7bad")
                {
                    Assert.DoesNotContain(bad, message, StringComparison.Ordinal);
                }
            }

            Assert.Empty(Find(environment, (key, "1")));
        }
    }

    [Theory]
    [InlineData("DetailedErrors", "TrUe")]
    [InlineData("ForwardedHeaders_Enabled", "TrUe")]
    [InlineData("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "TrUe")]
    [InlineData("AllowedHosts", "*")]
    [InlineData("AllowedHosts", "zq7.example;*")]
    [InlineData("AllowedHosts", "*.zq7.example")]
    [InlineData(LogLevelKey, "Trace")]
    [InlineData(LogLevelKey, "Debug")]
    [InlineData(LogLevelKey, "Information")]
    [InlineData(LogLevelKey, "information")]
    public void Unsafe_settings_are_refused_outside_Development_only(string key, string value)
    {
        var message = AssertOneAbout(Find("Production", (key, value)), key);

        if (value != "*")
        {
            Assert.DoesNotContain(value, message, StringComparison.Ordinal);
        }

        Assert.Empty(Find("Development", (key, value)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_host_list_is_refused_outside_Development(string? value)
    {
        AssertOneAbout(Find("Production", ("AllowedHosts", value)), "AllowedHosts");
        Assert.Empty(Find("Development", ("AllowedHosts", value)));
    }

    [Theory]
    [InlineData("DetailedErrors", "false")]
    [InlineData("ForwardedHeaders_Enabled", "false")]
    [InlineData("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "false")]
    [InlineData(LogLevelKey, "Error")]
    [InlineData(LogLevelKey, "Critical")]
    [InlineData(LogLevelKey, "None")]
    public void Safe_choices_raise_nothing(string key, string value) => Assert.Empty(Find("Production", (key, value)));

    // A provider's own levels, or a narrower category, would win over the agreed one and could log visitors' requests.
    [Theory]
    [InlineData("Logging:Console:LogLevel:Default", "Information", "Logging:Console:LogLevel")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore", "Information", "Logging:Console:LogLevel")]
    [InlineData("Logging:Console:LogLevel:Default", "Warning", "Logging:Console:LogLevel")]
    [InlineData("Logging:Debug:LogLevel:Default", "Trace", "Logging:Debug:LogLevel")]
    [InlineData(LogLevelKey + ".Hosting", "Information", LogLevelKey + ".Hosting")]
    [InlineData(LogLevelKey + ".HttpLogging", "Trace", LogLevelKey + ".HttpLogging")]
    [InlineData(LogLevelKey + ".Routing.Matching", "Debug", LogLevelKey + ".Routing.Matching")]
    [InlineData("Logging:LogLevel:microsoft.aspnetcore.hosting", "Information", LogLevelKey + ".Hosting")]
    public void Other_ways_of_logging_more_are_refused_outside_Development_only(string key, string value, string named)
    {
        var message = Assert.Single(Find("Production", (key, value)));

        // Settings names ignore capitals.
        Assert.StartsWith(named, message, StringComparison.OrdinalIgnoreCase);
        if (value != "Warning")
        {
            Assert.DoesNotContain(value, message, StringComparison.Ordinal);
        }

        Assert.Empty(Find("Development", (key, value)));
    }

    [Theory]
    [InlineData(".Hosting", "Warning")]
    [InlineData(".Hosting", "Error")]
    [InlineData(".Routing", "None")]
    public void A_narrower_category_at_Warning_or_above_raises_nothing(string category, string value) =>
        Assert.Empty(Find("Production", (LogLevelKey + category, value)));

    [Theory]
    [InlineData("Logging:Console:LogLevel:Default", "Logging:Console:LogLevel")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore", "Logging:Console:LogLevel")]
    [InlineData(LogLevelKey + ".Hosting", LogLevelKey + ".Hosting")]
    public void The_app_does_not_start_in_Production_with_extra_logging(string key, string named)
    {
        using var factory = new AppFactory { Settings = { [key] = "Information" } };

        var thrown = Record.Exception(() =>
        {
            using var client = factory.CreateClient();
        });

        Assert.True(thrown is not null, "The app started.");
        while (thrown is not null and not InvalidOperationException)
        {
            thrown = thrown.InnerException;
        }

        Assert.Contains(named, Assert.IsType<InvalidOperationException>(thrown).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Logging:Console:LogLevel:Default")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore")]
    [InlineData(LogLevelKey + ".Hosting")]
    public async Task The_app_starts_in_Development_with_extra_logging(string key)
    {
        using var factory = new AppFactory { EnvironmentName = "Development", Settings = { [key] = "Information" } };
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await client.Status("/health"));
    }

    // A wildcard rule can override the agreed level and log search text, so the name alone is refused.
    [Theory]
    [InlineData("Microsoft.*.Hosting.Diagnostics", "Information")]
    [InlineData("*.Hosting.Diagnostics", "Information")]
    [InlineData("Microsoft.*.Hosting.Diagnostics", "Warning")]
    public async Task A_wildcard_log_category_is_refused_outside_Development_only(string category, string value)
    {
        var key = "Logging:LogLevel:" + category;

        var message = AssertOneAbout(Find("Production", (key, value)), key);

        if (value != "Warning")
        {
            Assert.DoesNotContain(value, message, StringComparison.Ordinal);
        }

        Assert.Empty(Find("Development", (key, value)));

        using var factory = new AppFactory { EnvironmentName = "Development", Settings = { [key] = value } };
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await client.Status("/health"));
    }

    // ASP.NET reads "1" as true, so it must be refused like "true".
    [Fact]
    public void Detailed_errors_written_as_1_are_refused_outside_Development_only()
    {
        AssertOneAbout(Find("Production", ("DetailedErrors", "1")), "DetailedErrors");
        Assert.Empty(Find("Development", ("DetailedErrors", "1")));
    }

    // ASP.NET treats these as "any host", the same as "*".
    [Theory]
    [InlineData("[::]")]
    [InlineData("0.0.0.0")]
    [InlineData("zq7.example;[::]")]
    [InlineData("zq7.example;0.0.0.0")]
    public void Any_host_written_as_an_address_is_refused_outside_Development_only(string value)
    {
        var message = AssertOneAbout(Find("Production", ("AllowedHosts", value)), "AllowedHosts");

        Assert.DoesNotContain(value, message, StringComparison.Ordinal);
        Assert.Empty(Find("Development", ("AllowedHosts", value)));
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var messages = Find("Production", ("DetailedErrors", "true"), ("AllowedHosts", "*"));

        Assert.Equal(2, messages.Count);
        Assert.Contains(messages, message => message.StartsWith("DetailedErrors", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.StartsWith("AllowedHosts", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Zq7Staging", null, null, "nvironment")]
    [InlineData("Development", "RENDER", "zq7value", null)]
    [InlineData("Development", "WEBSITE_SITE_NAME", "zq7value", null)]
    [InlineData("Production", "DetailedErrors", "TrUe", "DetailedErrors")]
    [InlineData("Production", "AllowedHosts", "zq7.example;*", "AllowedHosts")]
    [InlineData("Production", LogLevelKey, "Information", LogLevelKey)]
    [InlineData("Production", "ForwardedHeaders_Enabled", "TrUe", "ForwardedHeaders_Enabled")]
    [InlineData("Production", "Limits:RequestsPerMinute", "zq7value", "Limits:RequestsPerMinute")]
    [InlineData("Production", "Limits:RequestBodyBytes", "-7351", "Limits:RequestBodyBytes")]
    [InlineData("Development", "Limits:ResultsPerPage", "0", "Limits:ResultsPerPage")]
    public void The_app_does_not_start_with_an_unsafe_setting(string environment, string? key, string? value, string? named)
    {
        using var factory = new AppFactory { EnvironmentName = environment };
        if (key is not null)
        {
            factory.Settings[key] = value!;
        }

        var thrown = Record.Exception(() =>
        {
            using var client = factory.CreateClient();
        });

        Assert.True(thrown is not null, "The app started.");
        while (thrown is not null and not InvalidOperationException)
        {
            thrown = thrown.InnerException;
        }

        var refusal = Assert.IsType<InvalidOperationException>(thrown);
        if (named is null)
        {
            // A host variable may be reported by its own name or as a problem with the environment.
            Assert.True(
                refusal.Message.Contains(key!, StringComparison.Ordinal) ||
                refusal.Message.Contains("environment", StringComparison.OrdinalIgnoreCase),
                $"The message does not say which setting is wrong: {refusal.Message}");
        }
        else
        {
            Assert.Contains(named, refusal.Message, StringComparison.Ordinal);
        }

        if (value is not null && value.Length > 1)
        {
            Assert.DoesNotContain(value, refusal.Message, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Zq7Staging", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task The_app_starts_with_the_shipped_settings(string environment)
    {
        using var factory = new AppFactory { EnvironmentName = environment };
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await client.Status("/health"));
    }

    [Fact]
    public void The_shipped_settings_are_the_agreed_values()
    {
        using var factory = new AppFactory();
        var configuration = factory.Services.GetRequiredService<IConfiguration>();

        foreach (var (key, value) in Defaults)
        {
            Assert.True(configuration[key] == value, $"{key} is '{configuration[key]}', expected '{value}'.");
        }
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "EventBooking.Web";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
