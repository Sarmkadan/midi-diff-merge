using System.Diagnostics;

namespace MidiDiffMerge.Cli;

public interface IGitRunner
{
    /// <summary>
    /// Runs git with the given arguments in a working directory and returns the exit code.
    /// </summary>
    int Run(string workingDirectory, IReadOnlyList<string> arguments);
}

public sealed class ProcessGitRunner : IGitRunner
{
    public int Run(string workingDirectory, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var a in arguments)
        {
            info.ArgumentList.Add(a);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("could not start git");
        process.WaitForExit();
        return process.ExitCode;
    }
}

/// <summary>
/// Registers mididiff as git textconv diff driver and merge driver, and maps *.mid / *.midi in .gitattributes.
/// </summary>
public sealed class GitInstaller
{
    public static readonly string[] AttributeLines = ["*.mid diff=midi merge=midi", "*.midi diff=midi merge=midi"];

    private readonly IGitRunner _git;

    public GitInstaller(IGitRunner git)
    {
        _git = git;
    }

    public static IReadOnlyList<IReadOnlyList<string>> ConfigCommands(bool global, string command = "mididiff")
    {
        var scope = global ? "--global" : "--local";
        return
        [
            ["config", scope, "diff.midi.textconv", command + " textconv"],
            ["config", scope, "diff.midi.cachetextconv", "true"],
            ["config", scope, "merge.midi.name", "semantic MIDI merge"],
            ["config", scope, "merge.midi.driver", command + " merge %O %A %B -o %A --report -"],
        ];
    }

    public int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var global = false;
        var repo = Directory.GetCurrentDirectory();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--global":
                    global = true;
                    break;
                case "--repo" when i + 1 < args.Length:
                    repo = args[++i];
                    break;
                default:
                    stderr.WriteLine($"unknown git-install argument {args[i]}");
                    return 2;
            }
        }

        foreach (var command in ConfigCommands(global))
        {
            var code = _git.Run(repo, command);
            if (code != 0)
            {
                stderr.WriteLine($"git {string.Join(' ', command)} failed with exit code {code}");
                return 2;
            }
        }

        if (global)
        {
            stdout.WriteLine("git drivers registered globally; add these lines to .gitattributes in each repository:");
            foreach (var line in AttributeLines)
            {
                stdout.WriteLine("  " + line);
            }

            return 0;
        }

        var added = EnsureAttributes(repo);
        stdout.WriteLine(added > 0 ? $"updated {Path.Combine(repo, ".gitattributes")}" : ".gitattributes already configured");
        stdout.WriteLine("git diff and git merge now use mididiff for .mid files");
        return 0;
    }

    /// <summary>
    /// Appends missing attribute lines; returns how many were added. Idempotent.
    /// </summary>
    public static int EnsureAttributes(string repo)
    {
        var path = Path.Combine(repo, ".gitattributes");
        var existing = File.Exists(path) ? File.ReadAllLines(path).Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal) : [];
        var missing = AttributeLines.Where(l => !existing.Contains(l)).ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        var prefix = File.Exists(path) && new FileInfo(path).Length > 0 && !File.ReadAllText(path).EndsWith('\n') ? "\n" : string.Empty;
        File.AppendAllText(path, prefix + string.Join('\n', missing) + "\n");
        return missing.Count;
    }
}
