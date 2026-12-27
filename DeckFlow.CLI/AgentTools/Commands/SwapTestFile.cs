using System.Text.Json;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Commands;

internal sealed class SwapTestFile
{
    public List<string> Swaps { get; } = [];
    public List<string> Keep { get; } = [];
    public Dictionary<string, (InteractionJob Jobs, InteractionTarget Hits)> Interaction { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, IReadOnlyList<string>> Tutors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static SwapTestFile Read(string? path)
    {
        var result = new SwapTestFile();
        if (path is null)
        {
            return result;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            foreach (var property in Properties(document.RootElement, "swaps file"))
            {
                switch (property.Name.ToUpperInvariant())
                {
                    case "SWAPS":
                        result.Swaps.AddRange(Names(property.Value, "swaps"));
                        break;
                    case "KEEP":
                        result.Keep.AddRange(Names(property.Value, "keep"));
                        break;
                    case "INTERACTION":
                        foreach (var card in Properties(property.Value, "interaction"))
                        {
                            if (string.IsNullOrWhiteSpace(card.Name))
                            {
                                throw new AgentToolInputException("Interaction corrections require a non-blank card name.");
                            }

                            result.Interaction.Add(card.Name, ReadCorrection(card));
                        }
                        break;
                    case "TUTORS":
                        foreach (var tutor in Properties(property.Value, "tutors"))
                        {
                            if (string.IsNullOrWhiteSpace(tutor.Name))
                            {
                                throw new AgentToolInputException("Tutor targets require a non-blank tutor name.");
                            }

                            result.Tutors.Add(tutor.Name, Names(tutor.Value, $"targets for tutor '{tutor.Name}'").ToArray());
                        }
                        break;
                    default:
                        throw new AgentToolInputException($"Unknown swaps file key '{property.Name}'.");
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            throw new AgentToolInputException($"Cannot read swaps file '{path}'. {ex.Message}");
        }
    }

    private static (InteractionJob, InteractionTarget) ReadCorrection(JsonProperty card)
    {
        InteractionJob jobs = InteractionJob.None;
        InteractionTarget hits = InteractionTarget.None;
        foreach (var property in Properties(card.Value, $"interaction for '{card.Name}'"))
        {
            switch (property.Name.ToUpperInvariant())
            {
                case "JOBS":
                    foreach (var name in EnumNames<InteractionJob>(property.Value, $"jobs for '{card.Name}'"))
                    {
                        jobs |= name;
                    }
                    break;
                case "HITS":
                    foreach (var name in EnumNames<InteractionTarget>(property.Value, $"hits for '{card.Name}'"))
                    {
                        hits |= name;
                    }
                    break;
                default:
                    throw new AgentToolInputException($"Unknown interaction key '{property.Name}' for '{card.Name}'.");
            }
        }

        return (jobs, hits);
    }

    private static IEnumerable<T> EnumNames<T>(JsonElement value, string field) where T : struct, Enum
    {
        foreach (string name in Names(value, field))
        {
            if (!Enum.GetNames<T>().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new AgentToolInputException($"Unknown name '{name}' in {field}.");
            }

            yield return Enum.Parse<T>(name, ignoreCase: true);
        }
    }

    private static IEnumerable<string> Names(JsonElement value, string field)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new AgentToolInputException($"Expected an array of names in {field}.");
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                throw new AgentToolInputException($"Expected a non-blank name in {field}, found {item.GetRawText()}.");
            }

            yield return item.GetString()!.Trim();
        }
    }

    private static IEnumerable<JsonProperty> Properties(JsonElement value, string field)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new AgentToolInputException($"Expected an object for {field}.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in value.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw new AgentToolInputException($"Duplicate key '{property.Name}' in {field}.");
            }

            yield return property;
        }
    }
}
