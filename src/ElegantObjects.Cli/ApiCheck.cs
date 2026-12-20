using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;

namespace ElegantObjects.Cli;

internal static class DotNet
{
    internal static async Task<string> Run(string directory, CancellationToken token, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start dotnet.");
        var output = process.StandardOutput.ReadToEndAsync(token);
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(true);
            throw;
        }
        var result = ((await output) + (await errors)).Trim();
        if (process.ExitCode != 0)
            throw new InputException("dotnet-" + arguments[0], result);
        return result;
    }
}

internal sealed class ApiCheck(string session, bool baseline) : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("eo-api-");
    private const string Project = """
        <Project>
          <Import Project="$(MSBuildSDKsPath)/Microsoft.NET.Sdk/targets/Microsoft.NET.ApiCompat.targets" />
          <Target Name="Compare" DependsOnTargets="CollectApiCompatInputs">
            <ValidateAssembliesTask LeftAssemblies="before.dll" RightAssemblies="after.dll"
              RoslynAssembliesPath="$(RoslynAssembliesPath)" EnableRuleCannotChangeParameterName="true" />
          </Target>
        </Project>
        """;

    internal async Task Add(Compilation compilation, TargetStamp stamp, CancellationToken token)
    {
        var file = FindingIdentity.Hash(stamp.Project + "\0" + stamp.Framework) + ".dll";
        var path = Path.Combine(temp.FullName, baseline ? file : "after.dll");
        await using (var stream = File.Create(path))
        {
            var result = compilation.Emit(stream, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false),
                cancellationToken: token);
            if (!result.Success)
                throw new InputException("api-unavailable", $"Cannot emit reference metadata for {stamp.Project}: {result.Diagnostics[0]}");
        }
        if (baseline)
            return;
        var reference = Path.Combine(session, "api", file);
        if (!File.Exists(reference))
            throw new InputException("api-unavailable", $"No API baseline for {stamp.Project} ({stamp.Framework}).");
        File.Copy(reference, Path.Combine(temp.FullName, "before.dll"), true);
        await File.WriteAllTextAsync(Path.Combine(temp.FullName, "Api.proj"), Project, token);
        try
        {
            await DotNet.Run(temp.FullName, token, "msbuild", "Api.proj", "-t:Compare", "-nologo", "-v:minimal");
        }
        catch (InputException exception) when (Regex.IsMatch(exception.Message, @"\bCP\d{4}\b"))
        {
            throw new InputException("api-breaking-change", $"{stamp.Project}: {exception.Message}");
        }
    }

    internal void Save()
    {
        var directory = Directory.CreateDirectory(Path.Combine(session, "api"));
        foreach (var file in temp.EnumerateFiles("*.dll"))
            file.CopyTo(Path.Combine(directory.FullName, file.Name), true);
    }

    public void Dispose() => temp.Delete(true);
}
