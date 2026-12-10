using MidiDiffMerge.Cli;

var invokedAs = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "mididiff");
var arguments = invokedAs.StartsWith("midimerge", StringComparison.OrdinalIgnoreCase) ? ["merge", .. args] : args;
return CliApp.Run(arguments, Console.Out, Console.Error, new ProcessGitRunner());
