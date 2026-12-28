using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// Several suites mutate session state (XA branches, session time zone, savepoints);
// run the whole assembly sequentially against the shared databases.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace OceanBaseConnector.IntegrationTests.Infrastructure;

/// <summary>
/// Tags every integration fact/theory with Category=Integration so IDEs and
/// `dotnet test --filter` can exclude or select the database suites.
/// </summary>
internal static class IntegrationTraits
{
    internal static readonly IReadOnlyCollection<KeyValuePair<string, string>> Category =
        new[] { new KeyValuePair<string, string>("Category", "Integration") };
}

public class IntegrationFactAttribute : FactAttribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => IntegrationTraits.Category;

    public IntegrationFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!IntegrationEnvironment.Requested)
            Skip = $"Integration environment not requested; set {IntegrationEnvironment.RequireIntegrationVariable}=1 plus a profiles configuration to run.";
    }
}

public class IntegrationTheoryAttribute : TheoryAttribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => IntegrationTraits.Category;

    public IntegrationTheoryAttribute(
        string? capability = null,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!IntegrationEnvironment.Requested)
            Skip = $"Integration environment not requested; set {IntegrationEnvironment.RequireIntegrationVariable}=1 plus a profiles configuration to run.";
        else if (capability is not null && !IntegrationEnvironment.Profiles.Any(profile => capability switch
        {
            "slowQuery" => profile.SlowQuery is not null,
            "alternateDatabase" => profile.AlternateDatabase is not null,
            "unsupportedAuth" => profile.UnsupportedAuthConnectionString is not null,
            "autocommitDisabled" => profile.AutocommitDisabledConnectionString is not null,
            "ob20" => profile.HasTag("ob20"),
            "trace" => profile.CreateBuilder().EnableFullLinkTrace,
            "tlsCa" => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(IntegrationEnvironment.TlsCaFileVariable)),
            _ => throw new ArgumentException("Unknown integration capability.", nameof(capability)),
        }))
            Skip = $"No selected profile provides the '{capability}' capability.";
    }
}

public sealed class ServerLimitationTheoryAttribute : IntegrationTheoryAttribute
{
    public ServerLimitationTheoryAttribute(
        string limitation,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(null, sourceFilePath, sourceLineNumber)
    {
        if (!IntegrationEnvironment.Requested) return;
        Skip = IntegrationEnvironment.Profiles.Any(profile => profile.HasServerLimitation(limitation))
            ? $"Server limitation '{limitation}' is confirmed for the selected profile and has matching Java evidence."
            : $"No selected profile declares server limitation '{limitation}'.";
    }
}

public sealed class ServerLimitationAwareTheoryAttribute : IntegrationTheoryAttribute
{
    public ServerLimitationAwareTheoryAttribute(
        string limitation,
        OceanBaseCompatibilityMode mode = OceanBaseCompatibilityMode.Oracle,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(null, sourceFilePath, sourceLineNumber)
    {
        if (!IntegrationEnvironment.Requested) return;
        var relevant = IntegrationEnvironment.Profiles.Where(profile => profile.Mode == mode).ToArray();
        if (relevant.Length == 0 || relevant.All(profile => profile.HasServerLimitation(limitation)))
            Skip = $"All selected profiles declare server limitation '{limitation}'.";
    }
}
