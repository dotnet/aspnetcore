// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace BlazorE2E.Matrix.Tasks;

/// <summary>
/// Generates the E2E test matrix from the compiled test assembly: the configurations that it declares with
/// [assembly: E2EConfiguration], each one's environment variables and test filter, and the CI shard that runs it.
/// </summary>
/// <remarks>
/// <para>
/// A test runs in the configurations whose options are at their defaults, except for the options (dimensions) that the
/// test declares with [DependsOnConfiguration], and in the configurations that run every test
/// ([E2EConfiguration(RunsAllTests = true)]). The filter of a configuration selects the tests whose categories include
/// every dimension that the configuration changes. <see cref="AllConfigurations"/> drops the filters, so that every test
/// runs in every configuration that its conditions allow.
/// </para>
/// <para>
/// The task reports a test that runs in no configuration of the matrix and a dimension that a class declares but that
/// adds no configuration in which its tests' conditions let them run. It drops the configurations that no test opts
/// into, and estimates each configuration's run time from the test conditions that it knows, to balance the shards.
/// The estimates don't affect which tests run: the conditions decide that when the tests run.
/// </para>
/// </remarks>
public sealed class GenerateE2EMatrix : Microsoft.Build.Utilities.Task
{
    private const string TestsNamespace = "Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure.";

    /// <summary>The compiled test assembly.</summary>
    [Required]
    public string AssemblyPath { get; set; }

    /// <summary>The directory to write the matrix files to, or empty to only return the configurations.</summary>
    public string OutputDirectory { get; set; }

    /// <summary>Whether to run every test in every configuration that its conditions allow.</summary>
    public bool AllConfigurations { get; set; }

    /// <summary>The number of CI shards to distribute the configurations across.</summary>
    public int ShardCount { get; set; } = 1;

    [Output]
    public ITaskItem[] Configurations { get; set; }

    public override bool Execute()
    {
        List<CatalogEntry> catalog;
        List<TestCase> tests;
        Dictionary<string, long> dimensionValues;
        Dictionary<string, string> variables;
        string categoryPrefix;
        using (var reader = new TestAssemblyReader(AssemblyPath))
        {
            catalog = reader.ReadConfigurations();
            tests = reader.ReadTests();
            dimensionValues = reader.ReadEnumValues(TestsNamespace + "ConfigurationDimensions");
            variables = reader.ReadStringConstants(TestsNamespace + "TestConfiguration");
            categoryPrefix = reader.ReadStringConstants(TestsNamespace + "DependsOnConfigurationAttribute")["CategoryPrefix"];
        }

        if (catalog.Count == 0)
        {
            Log.LogError($"The test assembly '{AssemblyPath}' declares no [assembly: E2EConfiguration].");
            return false;
        }

        var dimensions = new MatrixDimensions(dimensionValues, categoryPrefix);
        var configurations = catalog.Select(entry => new MatrixConfiguration(entry, dimensions, variables, AllConfigurations)).ToList();

        if (!AllConfigurations)
        {
            ReportTestsThatRunNowhere(tests, configurations, dimensions);
            ReportDimensionsThatAddNoConfiguration(tests, configurations, dimensions);
        }

        foreach (var configuration in configurations)
        {
            var selected = tests.Where(configuration.Selects).ToList();
            configuration.SelectedTests = selected.Sum(test => test.Cases);
            configuration.EstimatedTests = selected.Where(test => Conditions.AreMet(test, configuration)).Sum(test => test.Cases);
        }

        var included = configurations.Where(configuration => configuration.SelectedTests > 0).ToList();
        foreach (var dropped in configurations.Except(included))
        {
            Log.LogMessage(MessageImportance.High, $"E2E matrix: no test depends on {string.Join(" and ", dimensions.GetNames(dropped.Dimensions))}, so the matrix doesn't run '{dropped.Name}'.");
        }

        AssignShards(included, Math.Max(1, ShardCount));
        LogSummary(included);

        if (!string.IsNullOrEmpty(OutputDirectory))
        {
            WriteFiles(included);
        }

        Configurations = included.Select(configuration => configuration.ToTaskItem()).ToArray();
        return !Log.HasLoggedErrors;
    }

    private void ReportTestsThatRunNowhere(List<TestCase> tests, List<MatrixConfiguration> configurations, MatrixDimensions dimensions)
    {
        foreach (var test in tests)
        {
            var allowed = configurations.Where(configuration => Conditions.AreMet(test, configuration)).ToList();
            if (allowed.Count == 0 || allowed.Any(configuration => configuration.Selects(test)))
            {
                continue;
            }

            var needed = allowed.Aggregate(~0, (common, configuration) => common & configuration.Dimensions) & ~test.Dimensions;
            Log.LogError(
                subcategory: null,
                errorCode: "E2EMATRIX001",
                helpKeyword: null,
                file: null,
                lineNumber: 0,
                columnNumber: 0,
                endLineNumber: 0,
                endColumnNumber: 0,
                message: $"{test.ClassName}.{test.MethodName} runs in no configuration of the test matrix. Its conditions allow only " +
                    $"{string.Join(", ", allowed.Select(configuration => configuration.Name))}, which change " +
                    $"{string.Join(" and ", dimensions.GetNames(needed))}. Declare that the test depends on them with " +
                    $"[DependsOnConfiguration({string.Join(" | ", dimensions.GetNames(needed).Select(name => "ConfigurationDimensions." + name))})].");
        }
    }

    // A dimension that a class declares must run some of its tests in a configuration that changes the dimension.
    // Otherwise the declaration claims coverage that the tests' conditions rule out.
    private void ReportDimensionsThatAddNoConfiguration(List<TestCase> tests, List<MatrixConfiguration> configurations, MatrixDimensions dimensions)
    {
        foreach (var testClass in tests.GroupBy(test => test.ClassName))
        {
            foreach (var (name, value) in dimensions.All)
            {
                var declaring = testClass.Where(test => (test.Dimensions & value) != 0).ToList();
                // A configuration that runs every test runs these tests anyway, so the declaration doesn't add it.
                var changing = configurations.Where(configuration => (configuration.Dimensions & value) != 0 && !configuration.RunsAllTests).ToList();
                if (declaring.Count == 0 || declaring.Any(test => changing.Any(configuration => configuration.Selects(test) && Conditions.AreMet(test, configuration))))
                {
                    continue;
                }

                Log.LogError(
                    subcategory: null,
                    errorCode: "E2EMATRIX002",
                    helpKeyword: null,
                    file: null,
                    lineNumber: 0,
                    columnNumber: 0,
                    endLineNumber: 0,
                    endColumnNumber: 0,
                    message: $"{testClass.Key} declares that its tests depend on {name}, but their conditions skip them in every " +
                        $"configuration that changes {name}. Remove ConfigurationDimensions.{name} from its [DependsOnConfiguration].");
            }
        }
    }

    // Longest first, each to the shard with the least work so far.
    private static void AssignShards(List<MatrixConfiguration> configurations, int shardCount)
    {
        var load = new double[shardCount];
        foreach (var configuration in configurations.OrderByDescending(configuration => configuration.EstimatedMinutes).ThenBy(configuration => configuration.Name, StringComparer.Ordinal))
        {
            var shard = Array.IndexOf(load, load.Min());
            load[shard] += configuration.EstimatedMinutes;
            configuration.Shard = shard + 1;
        }
    }

    private void LogSummary(List<MatrixConfiguration> configurations)
    {
        var summary = new StringBuilder();
        summary.AppendLine(FormattableString.Invariant($"E2E matrix ({(AllConfigurations ? "all configurations" : "each test in the configurations it depends on")}, {Math.Max(1, ShardCount)} shard(s)):"));
        foreach (var configuration in configurations.OrderBy(configuration => configuration.Shard).ThenBy(configuration => configuration.Name, StringComparer.Ordinal))
        {
            summary.AppendLine(FormattableString.Invariant($"  shard {configuration.Shard}: {configuration.Name,-40} ~{configuration.EstimatedTests,4} tests ~{configuration.EstimatedMinutes,5:F1} min  {(configuration.Filter.Length == 0 ? "(no filter)" : configuration.Filter)}"));
        }

        summary.Append(FormattableString.Invariant($"  total: ~{configurations.Sum(configuration => configuration.EstimatedTests)} tests, ~{configurations.Sum(configuration => configuration.EstimatedMinutes):F0} min"));
        Log.LogMessage(MessageImportance.High, summary.ToString());
    }

    private void WriteFiles(List<MatrixConfiguration> configurations)
    {
        if (Directory.Exists(OutputDirectory))
        {
            Directory.Delete(OutputDirectory, recursive: true);
        }

        Directory.CreateDirectory(OutputDirectory);
        foreach (var configuration in configurations)
        {
            File.WriteAllText(Path.Combine(OutputDirectory, configuration.Name + ".env"), string.Concat(configuration.Environment.Select(variable => $"{variable.Key}={variable.Value}\n")));
            File.WriteAllText(Path.Combine(OutputDirectory, configuration.Name + ".filter"), configuration.Filter + "\n");
        }

        foreach (var shard in configurations.GroupBy(configuration => configuration.Shard))
        {
            File.WriteAllText(Path.Combine(OutputDirectory, $"shard-{shard.Key}.txt"), string.Concat(shard.OrderBy(configuration => configuration.Name, StringComparer.Ordinal).Select(configuration => configuration.Name + "\n")));
        }

        var json = new StringBuilder();
        json.Append("{\n  \"allConfigurations\": ").Append(AllConfigurations ? "true" : "false").Append(",\n  \"configurations\": [\n");
        for (var i = 0; i < configurations.Count; i++)
        {
            var configuration = configurations[i];
            json.Append("    { \"name\": ").Append(Quote(configuration.Name))
                .Append(", \"shard\": ").Append(configuration.Shard)
                .Append(", \"environment\": { ").Append(string.Join(", ", configuration.Environment.Select(variable => Quote(variable.Key) + ": " + Quote(variable.Value)))).Append(" }")
                .Append(", \"filter\": ").Append(Quote(configuration.Filter))
                .Append(", \"selectedTests\": ").Append(configuration.SelectedTests)
                .Append(", \"estimatedTests\": ").Append(configuration.EstimatedTests)
                .Append(", \"estimatedMinutes\": ").Append(configuration.EstimatedMinutes.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" }").Append(i < configurations.Count - 1 ? ",\n" : "\n");
        }

        json.Append("  ]\n}\n");
        File.WriteAllText(Path.Combine(OutputDirectory, "matrix.json"), json.ToString());
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

internal sealed class CatalogEntry
{
    public string Name { get; set; }

    // Null when the attribute doesn't set the option.
    public string HostingModel { get; set; }

    public string RenderMode { get; set; }

    public string Interactivity { get; set; }

    public bool? Prerender { get; set; }

    public string AutoVisit { get; set; }

    public double EstimatedSecondsPerTest { get; set; } = 0.5;

    public bool RunsAllTests { get; set; }
}

internal sealed class MatrixDimensions(Dictionary<string, long> values, string categoryPrefix)
{
    public int Interactivity { get; } = (int)values["Interactivity"];

    public int Prerendering { get; } = (int)values["Prerendering"];

    public int AutoRenderMode { get; } = (int)values["AutoRenderMode"];

    public IEnumerable<(string Name, int Value)> All => [("Interactivity", Interactivity), ("Prerendering", Prerendering), ("AutoRenderMode", AutoRenderMode)];

    public IEnumerable<string> GetNames(int dimensions)
    {
        foreach (var (name, value) in All)
        {
            if ((dimensions & value) != 0)
            {
                yield return name;
            }
        }
    }

    public string GetCategory(string name) => categoryPrefix + name;
}

// A configuration of the matrix, resolved like TestConfiguration.FromEnvironment resolves the environment variables.
internal sealed class MatrixConfiguration
{
    private readonly bool _runsAllTests;

    public MatrixConfiguration(CatalogEntry entry, MatrixDimensions dimensions, Dictionary<string, string> variables, bool runsAllTests)
    {
        Name = entry.Name;
        SecondsPerTest = entry.EstimatedSecondsPerTest;
        RunsAllTests = entry.RunsAllTests;
        _runsAllTests = runsAllTests || entry.RunsAllTests;

        HostingModel = entry.HostingModel ?? "WebApp";
        switch (HostingModel)
        {
            case "StandaloneWebAssembly":
                RenderMode = "WebAssembly";
                Interactivity = "Global";
                Prerender = false;
                break;
            case "WebView":
                RenderMode = "WebView";
                Interactivity = "Global";
                Prerender = false;
                break;
            default:
                RenderMode = entry.RenderMode ?? "Server";
                Interactivity = RenderMode == "Static" ? "Global" : entry.Interactivity ?? "Global";
                Prerender = RenderMode != "Static" && (entry.Prerender ?? true);
                AutoVisit = RenderMode == "Auto" ? entry.AutoVisit ?? "FirstVisit" : null;
                break;
        }

        if (IsWebApp && IsInteractive && Interactivity == "PerPage")
        {
            Dimensions |= dimensions.Interactivity;
        }

        if (IsWebApp && IsInteractive && !Prerender)
        {
            Dimensions |= dimensions.Prerendering;
        }

        if (RenderMode == "Auto")
        {
            Dimensions |= dimensions.AutoRenderMode;
        }

        Filter = _runsAllTests ? "" : string.Join("&", dimensions.GetNames(Dimensions).Select(name => "TestCategory=" + dimensions.GetCategory(name)));

        AddVariable(variables["HostingModelVariable"], entry.HostingModel);
        AddVariable(variables["RenderModeVariable"], entry.RenderMode);
        AddVariable(variables["AutoVisitVariable"], entry.AutoVisit);
        AddVariable(variables["InteractivityVariable"], entry.Interactivity);
        AddVariable(variables["PrerenderVariable"], entry.Prerender is { } prerender ? (prerender ? "true" : "false") : null);
    }

    public string Name { get; }

    // Whether the catalog marks the configuration to run every test ([E2EConfiguration(RunsAllTests = true)]).
    public bool RunsAllTests { get; }

    public double SecondsPerTest { get; }

    public string HostingModel { get; }

    public string RenderMode { get; }

    public string Interactivity { get; }

    public bool Prerender { get; }

    public string AutoVisit { get; }

    // The dimensions that the configuration changes from their defaults.
    public int Dimensions { get; }

    public string Filter { get; }

    public List<KeyValuePair<string, string>> Environment { get; } = new();

    public int SelectedTests { get; set; }

    public int EstimatedTests { get; set; }

    public double EstimatedMinutes => EstimatedTests * SecondsPerTest / 60;

    public int Shard { get; set; }

    public bool IsWebApp => HostingModel == "WebApp";

    public bool IsInteractive => RenderMode != "Static";

    public string PageRendererName => RenderMode == "Auto" ? (AutoVisit == "ReturningVisit" ? "WebAssembly" : "Server") : RenderMode;

    public bool RendersOnServer => IsWebApp && (RenderMode == "Static" || Prerender);

    public bool RunsMixedRenderModeTests => IsWebApp && RenderMode == "Auto" && Interactivity == "Global" && Prerender && AutoVisit == "FirstVisit";

    // Whether the configuration runs the test: every test when the matrix runs all configurations, otherwise the tests that
    // depend on every dimension that the configuration changes.
    public bool Selects(TestCase test) => _runsAllTests || (Dimensions & ~test.Dimensions) == 0;

    public ITaskItem ToTaskItem()
    {
        var item = new TaskItem(Name);
        item.SetMetadata("Filter", Filter);
        item.SetMetadata("Environment", string.Join(";", Environment.Select(variable => $"{variable.Key}={variable.Value}")));
        item.SetMetadata("WindowsPreCommands", string.Join(";", Environment.Select(variable => $"set \"{variable.Key}={variable.Value}\"")));
        item.SetMetadata("UnixPreCommands", string.Join(";", Environment.Select(variable => $"export {variable.Key}={variable.Value}")));
        item.SetMetadata("Shard", Shard.ToString(CultureInfo.InvariantCulture));
        item.SetMetadata("EstimatedTests", EstimatedTests.ToString(CultureInfo.InvariantCulture));
        item.SetMetadata("EstimatedMinutes", EstimatedMinutes.ToString("F1", CultureInfo.InvariantCulture));
        return item;
    }

    private void AddVariable(string name, string value)
    {
        if (value is not null)
        {
            Environment.Add(new KeyValuePair<string, string>(name, value));
        }
    }
}

// Mirrors the condition attributes of the test project, to estimate where tests run and to find tests that run nowhere.
// Conditions that it doesn't know count as met.
internal static class Conditions
{
    private static readonly Dictionary<string, Func<MatrixConfiguration, bool>> s_conditions = new(StringComparer.Ordinal)
    {
        ["RequiresCircuitAttribute"] = c => c.IsWebApp && c.PageRendererName == "Server",
        ["RequiresGlobalInteractivityAttribute"] = c => c.IsInteractive && c.Interactivity == "Global",
        ["RequiresInteractivityAttribute"] = c => c.IsInteractive,
        ["RequiresMixedRenderModesAttribute"] = c => c.RunsMixedRenderModeTests,
        ["RequiresPrerenderingAttribute"] = c => c.IsWebApp && c.IsInteractive && c.Prerender,
        ["RequiresServerSideRenderingAttribute"] = c => c.RendersOnServer,
        ["RequiresStandaloneWebAssemblyAttribute"] = c => c.HostingModel == "StandaloneWebAssembly",
        ["RequiresStaticRenderingAttribute"] = c => c.RenderMode == "Static",
        ["RequiresTestSignInAttribute"] = c => c.HostingModel is "WebApp" or "StandaloneWebAssembly",
        ["RequiresWebAppAttribute"] = c => c.IsWebApp,
        ["RequiresWebAssemblyAttribute"] = c => c.PageRendererName == "WebAssembly",
        ["ExcludesPerPageInteractivityAttribute"] = c => !(c.IsWebApp && c.IsInteractive && c.Interactivity == "PerPage"),
        ["IgnoreAttribute"] = c => false,
    };

    public static bool AreMet(TestCase test, MatrixConfiguration configuration)
        => test.Attributes.All(attribute => !s_conditions.TryGetValue(attribute.Name, out var isMet) || isMet(configuration));
}
