using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace OutboxSaga.Integration.Tests;

/// <summary>
/// A Fact that is skipped, with a clear message, when no Docker engine answers.
/// With SAGA_REQUIRE_DOCKER=true (set in CI) the test runs anyway and fails if Docker is missing.
/// </summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!DockerAvailability.ShouldRun)
        {
            Skip = DockerAvailability.SkipReason;
        }
    }
}

public static class DockerAvailability
{
    public const string SkipReason =
        "Docker indisponível: teste de PostgreSQL e RabbitMQ (Testcontainers) pulado. Inicie o Docker e rode de novo.";

    private static readonly Lazy<bool> Available = new(ProbeDocker);

    public static bool Required =>
        string.Equals(Environment.GetEnvironmentVariable("SAGA_REQUIRE_DOCKER"), "true", StringComparison.OrdinalIgnoreCase);

    public static bool ShouldRun => Required || Available.Value;

    /// <summary>Asks the Docker CLI for the engine version; any failure means "not available".</summary>
    private static bool ProbeDocker()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info --format {{.ServerVersion}}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (process is null)
            {
                return false;
            }

            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(20)))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            // Docker CLI is not installed.
            return false;
        }
    }
}
