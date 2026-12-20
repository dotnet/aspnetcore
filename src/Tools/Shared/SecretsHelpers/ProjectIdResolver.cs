// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO;
using Microsoft.AspNetCore.Tools;
using Microsoft.Extensions.CommandLineUtils;
using Microsoft.Extensions.Tools.Internal;

/// <summary>
/// This API supports infrastructure and is not intended to be used
/// directly from your code. This API may change or be removed in future releases.
/// </summary>
internal sealed class ProjectIdResolver
{
    private const string DefaultConfig = "Debug";
    private readonly IReporter _reporter;
    private readonly string _workingDirectory;

    public ProjectIdResolver(IReporter reporter, string workingDirectory)
    {
        _workingDirectory = workingDirectory;
        _reporter = reporter;
    }

    public string Resolve(string project, string configuration)
    {
        var finder = new MsBuildProjectFinder(_workingDirectory);
        string projectFile;
        try
        {
            projectFile = finder.FindMsBuildProject(project);
        }
        catch (Exception ex)
        {
            _reporter.Error(ex.Message);
            return null;
        }

        _reporter.Verbose(SecretsHelpersResources.FormatMessage_Project_File_Path(projectFile));

        configuration = !string.IsNullOrEmpty(configuration)
            ? configuration
            : DefaultConfig;

        if (IsFileBasedApp(projectFile))
        {
            return ResolveFileBasedApp(projectFile, configuration);
        }

        var outputFile = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = DotNetMuxer.MuxerPathOrDefault(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                InheritedHandles = [],
                ArgumentList =
                    {
                        "build",
                        projectFile,
                        "--nologo",
                        "--disable-build-servers",
                        "--no-restore",
                        "-getProperty=UserSecretsId",
                        "-getResultOutputFile=" + outputFile,
                        "/p:Configuration=" + configuration,
                    }
            };

#if DEBUG
            _reporter.Verbose($"Invoking '{psi.FileName} {string.Join(' ', psi.ArgumentList)}'");
#endif

            ProcessTextOutput processOutput = Process.RunAndCaptureText(psi);

            if (processOutput.ExitStatus.ExitCode != 0)
            {
                _reporter.Verbose(processOutput.StandardOutput);
                _reporter.Verbose(processOutput.StandardError);
                _reporter.Error($"Exit code: {processOutput.ExitStatus.ExitCode}");
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectFailedToLoad(projectFile));
                return null;
            }

            if (!File.Exists(outputFile))
            {
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectMissingId(projectFile));
                return null;
            }

            var id = File.ReadAllText(outputFile)?.Trim();
            if (string.IsNullOrEmpty(id))
            {
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectMissingId(projectFile));
            }
            return id;

        }
        finally
        {
            TryDelete(outputFile);
        }
    }

    private string ResolveFileBasedApp(string projectFile, string configuration)
    {
        var outputFile = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = DotNetMuxer.MuxerPathOrDefault(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                InheritedHandles = [],
                ArgumentList =
                    {
                        "build",
                        projectFile,
                        "--nologo",
                        "--disable-build-servers",
                        "--no-restore",
                        "-getProperty=UserSecretsId",
                        "-getResultOutputFile=" + outputFile,
                        "/p:Configuration=" + configuration,
                    }
            };
            DisableBuildServerReuse(psi);

#if DEBUG
            _reporter.Verbose($"Invoking '{psi.FileName} {string.Join(' ', psi.ArgumentList)}'");
#endif

            ProcessTextOutput processOutput = Process.RunAndCaptureText(psi);

            if (processOutput.ExitStatus.ExitCode != 0)
            {
                _reporter.Verbose(processOutput.StandardOutput);
                _reporter.Verbose(processOutput.StandardError);
                _reporter.Error($"Exit code: {processOutput.ExitStatus.ExitCode}");
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectFailedToLoad(projectFile));
                return null;
            }

            if (!File.Exists(outputFile))
            {
                _reporter.Verbose(processOutput.StandardOutput);
                _reporter.Verbose(processOutput.StandardError);
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectMissingId(projectFile));
                return null;
            }

            var id = File.ReadAllText(outputFile).Trim();
            if (string.IsNullOrEmpty(id))
            {
                _reporter.Verbose(processOutput.StandardOutput);
                _reporter.Verbose(processOutput.StandardError);
                _reporter.Error(SecretsHelpersResources.FormatError_ProjectMissingId(projectFile));
                return null;
            }
            return id;
        }
        finally
        {
            TryDelete(outputFile);
        }
    }

    internal static bool IsFileBasedApp(string projectFile) =>
        string.Equals(Path.GetExtension(projectFile), ".cs", StringComparison.OrdinalIgnoreCase);

    private static void DisableBuildServerReuse(ProcessStartInfo psi) =>
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        catch
        {
            // whatever
        }
    }
}
