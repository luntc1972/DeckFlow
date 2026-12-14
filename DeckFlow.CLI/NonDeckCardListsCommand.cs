using System.CommandLine;
using System.CommandLine.Invocation;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.CLI;

internal static class NonDeckCardListsCommand
{
    public static Command Create()
    {
        var command = new Command("generate-non-deck-card-lists",
            "Generate both non-deck card name lists from a local Scryfall oracle_cards JSON array. Writes to the current directory by default.");
        var bulkOption = new Option<FileInfo>("--scryfall-bulk")
        {
            Description = "Path to the local Scryfall oracle_cards bulk file.",
            IsRequired = true,
        };
        var outDirOption = new Option<DirectoryInfo>("--out-dir", () => new DirectoryInfo(Directory.GetCurrentDirectory()))
        {
            Description = "Directory where both list files will be written.",
        };
        command.AddOption(bulkOption);
        command.AddOption(outDirOption);
        command.SetHandler(async (InvocationContext invocation) =>
        {
            var bulkFile = invocation.ParseResult.GetValueForOption(bulkOption)!;
            var outDir = invocation.ParseResult.GetValueForOption(outDirOption)!;
            var cancellationToken = invocation.GetCancellationToken();
            using var bulk = bulkFile.OpenRead();
            var lists = await NonDeckCardListGenerator.GenerateAsync(bulk, cancellationToken);

            outDir.Create();
            await WriteListAsync(Path.Combine(outDir.FullName, NonDeckCardLists.NamesFileName), lists.Names, cancellationToken);
            await WriteListAsync(Path.Combine(outDir.FullName, NonDeckCardLists.RealCollisionsFileName), lists.RealCollisions, cancellationToken);
        });
        return command;
    }

    private static Task WriteListAsync(string path, string[] names, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(path, names.Length == 0 ? string.Empty : string.Join('\n', names) + "\n", cancellationToken);
}
