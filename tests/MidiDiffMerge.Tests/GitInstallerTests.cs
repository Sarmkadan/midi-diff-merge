using MidiDiffMerge.Cli;

namespace MidiDiffMerge.Tests;

public sealed class GitInstallerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-git-install-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string AttributesPath => Path.Combine(_dir, ".gitattributes");

    private void WriteAttributes(string content) => File.WriteAllText(AttributesPath, content);

    private static (int Code, string Out, string Err, RecordingGitRunner Git) Install(Func<int, int>? exitCodes, params string[] args)
    {
        var git = new RecordingGitRunner(exitCodes ?? (_ => 0));
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = new GitInstaller(git).Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString(), git);
    }

    [Fact]
    public void EnsureAttributes_NoFile_CreatesWithBothLines()
    {
        var added = GitInstaller.EnsureAttributes(_dir);

        Assert.Equal(2, added);
        Assert.Equal("*.mid diff=midi merge=midi\n*.midi diff=midi merge=midi\n", File.ReadAllText(AttributesPath));
    }

    [Fact]
    public void EnsureAttributes_ExistingFileWithoutTrailingNewline_AddsSeparator()
    {
        WriteAttributes("*.png binary");

        var added = GitInstaller.EnsureAttributes(_dir);

        Assert.Equal(2, added);
        Assert.Equal("*.png binary\n*.mid diff=midi merge=midi\n*.midi diff=midi merge=midi\n", File.ReadAllText(AttributesPath));
    }

    [Fact]
    public void EnsureAttributes_OneLinePresent_AddsOnlyMissing()
    {
        WriteAttributes("*.mid diff=midi merge=midi\n");

        var added = GitInstaller.EnsureAttributes(_dir);

        Assert.Equal(1, added);
        Assert.Equal("*.mid diff=midi merge=midi\n*.midi diff=midi merge=midi\n", File.ReadAllText(AttributesPath));
    }

    [Fact]
    public void EnsureAttributes_LinePresentWithTrailingSpaces_IsRecognised()
    {
        const string original = "*.mid diff=midi merge=midi   \n*.midi diff=midi merge=midi\t\n";
        WriteAttributes(original);
        var before = File.ReadAllBytes(AttributesPath);

        var added = GitInstaller.EnsureAttributes(_dir);

        Assert.Equal(0, added);
        Assert.Equal(before, File.ReadAllBytes(AttributesPath));
    }

    [Fact]
    public void EnsureAttributes_EmptyExistingFile_NoLeadingBlankLine()
    {
        WriteAttributes(string.Empty);

        var added = GitInstaller.EnsureAttributes(_dir);

        Assert.Equal(2, added);
        Assert.Equal("*.mid diff=midi merge=midi\n*.midi diff=midi merge=midi\n", File.ReadAllText(AttributesPath));
    }

    [Fact]
    public void Run_UnknownArgument_ReturnsTwoAndPrintsName()
    {
        var result = Install(null, "--bogus", "--repo", _dir);

        Assert.Equal(2, result.Code);
        Assert.Contains("unknown git-install argument --bogus", result.Err, StringComparison.Ordinal);
        Assert.Empty(result.Git.Calls);
    }

    [Fact]
    public void Run_RepoWithoutValue_ReturnsTwo()
    {
        var result = Install(null, "--repo");

        Assert.Equal(2, result.Code);
        Assert.Contains("unknown git-install argument --repo", result.Err, StringComparison.Ordinal);
        Assert.Empty(result.Git.Calls);
    }

    [Fact]
    public void Run_GitFailure_StopsAtFirstFailingCommand()
    {
        var result = Install(i => i == 1 ? 1 : 0, "--repo", _dir);

        Assert.Equal(2, result.Code);
        Assert.Equal(2, result.Git.Calls.Count);
        Assert.Contains("git config --local diff.midi.cachetextconv true failed with exit code 1", result.Err, StringComparison.Ordinal);
        Assert.False(File.Exists(AttributesPath));
    }

    [Fact]
    public void Run_Global_DoesNotTouchGitattributesAndUsesGlobalScope()
    {
        var result = Install(null, "--global", "--repo", _dir);

        Assert.Equal(0, result.Code);
        Assert.Equal(4, result.Git.Calls.Count);
        Assert.All(result.Git.Calls, call => Assert.Contains("--global", call));
        Assert.All(result.Git.WorkingDirectories, dir => Assert.Equal(_dir, dir));
        Assert.False(File.Exists(AttributesPath));
        Assert.Contains("  *.mid diff=midi merge=midi", result.Out, StringComparison.Ordinal);
        Assert.Contains("  *.midi diff=midi merge=midi", result.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_Local_UsesLocalScopeAndRepoAsWorkingDirectory()
    {
        var result = Install(null, "--repo", _dir);

        Assert.Equal(0, result.Code);
        Assert.Equal(4, result.Git.Calls.Count);
        Assert.All(result.Git.Calls, call => Assert.Contains("--local", call));
        Assert.All(result.Git.Calls, call => Assert.DoesNotContain("--global", call));
        Assert.All(result.Git.WorkingDirectories, dir => Assert.Equal(_dir, dir));
        Assert.Equal("*.mid diff=midi merge=midi\n*.midi diff=midi merge=midi\n", File.ReadAllText(AttributesPath));
    }

    [Fact]
    public void ConfigCommands_MergeDriverUsesCustomCommandName()
    {
        var commands = GitInstaller.ConfigCommands(false, "midimerge-x");

        Assert.Contains(commands, c => c.Contains("midimerge-x textconv"));
        Assert.Contains(commands, c => c.Contains("midimerge-x merge %O %A %B -o %A --report -"));
    }

    private sealed class RecordingGitRunner(Func<int, int> exitCodes) : IGitRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public List<string> WorkingDirectories { get; } = [];

        public int Run(string workingDirectory, IReadOnlyList<string> arguments)
        {
            var index = Calls.Count;
            Calls.Add(arguments.ToList());
            WorkingDirectories.Add(workingDirectory);
            return exitCodes(index);
        }
    }
}
