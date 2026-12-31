using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommands : Command
{
    private readonly AgentCommandSession _session;
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;

    private AgentCommands(AgentCommandSession session, TextWriter stdout, TextWriter stderr)
        : base("agent", "Manage a sealed DeckFlow agent run and emit a single JSON result.")
    {
        _session = session;
        _stdout = stdout;
        _stderr = stderr;
    }

    /// <summary>Builds session commands with injected console, environment, and optional local test dependencies.</summary>
    public static AgentCommands Build(
        Func<string, string?> getEnvironment,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin,
        TimeProvider? clock = null,
        IAgentRunRootProbe? rootProbe = null,
        Func<AgentRunStore, string, string, AgentObservationSession>? observationFactory = null,
        Func<ServiceProvider>? cardResolutionServices = null) =>
        Build(getEnvironment, stdout, stderr, stdin, clock, rootProbe, observationFactory, cardResolutionServices, null);

    internal static AgentCommands Build(
        Func<string, string?> getEnvironment,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin,
        TimeProvider? clock,
        IAgentRunRootProbe? rootProbe,
        Func<AgentRunStore, string, string, AgentObservationSession>? observationFactory,
        Func<ServiceProvider>? cardResolutionServices,
        Func<AgentRunDeckRulings, IAgentGoalEvidenceProducer?>? goalEvidenceProducerFactory,
        Func<CategoryKnowledgeApiClientOptions, ServiceProvider>? apiRoleServices = null)
    {
        var group = new AgentCommands(
            new AgentCommandSession(getEnvironment, stdin, clock ?? TimeProvider.System, rootProbe, observationFactory,
                cardResolutionServices, goalEvidenceProducerFactory, apiRoleServices),
            stdout, stderr);
        group.Configure();
        return group;
    }

    internal Task<int> UsageAsync(string command, bool help)
    {
        const string usage = "Use agent init, status, compare, observe, discover, import, preview, apply, reject, rollback, ruling, or finish.";
        return WriteAsync(command, new Request(), help ? new { Usage = usage } : null, null,
            help ? null : new
            {
                Code = "MalformedInput",
                Message = usage
            },
            help ? AgentCommandExitCodes.Ok : AgentCommandExitCodes.MalformedInput);
    }

    private void Configure()
    {
        var run = new Argument<string>("runId");
        var revision = new Argument<string>("revisionId");
        var preview = new Argument<string>("previewId");
        var spec = new Argument<string>("runSpecPath");
        var budget = new Argument<string>("budgetPath");
        var rationale = new Argument<string>("rationale");
        var target = new Argument<string>("targetRevisionId");
        var expected = new Argument<string>("expectedCurrentRevisionId");
        var revisionOrTool = new Argument<string>("revisionIdOrTool");
        var tool = new Argument<string?>("tool") { Arity = ArgumentArity.ZeroOrOne };
        var observeRevision = new Option<string?>("--revision", "Stored revision ID. Analyze runs can observe any indexed version.");
        var statusContext = new Option<bool>("--context", "Include the sealed objective and current revision context.");
        var role = new Option<string?>("--role", "Discovery role key (required for discover).");
        var against = new Option<string?>("--against", "Second stored revision ID (required for compare and diff).");
        var authorization = new Option<string?>("--authorization", "Path to user rollback authorization JSON.");
        var previewInput = new Option<string?>("--input", "JSON file name in DECKFLOW_AGENT_INPUT_DIR.");
        var expectedPreviewHash = new Option<string?>("--expected-preview-hash",
            "Hash of the stored evaluation that the owner saw. A decision on a different stored evaluation is refused.");
        var importAuthorization = new Option<string?>("--authorization", "Path to user import authorization JSON.");

        Add("init", "Create a user-authorized run.", [spec, budget], null,
            (context, request) => _session.InitAsync(context.ParseResult.GetValueForArgument(spec),
                context.ParseResult.GetValueForArgument(budget), request, context.GetCancellationToken()));
        Add("status", "Read state, budget, observation health, and the current decklist.", [run, statusContext], run,
            (context, request) =>
            {
                request.IncludeContext = context.ParseResult.GetValueForOption(statusContext);
                return Task.FromResult<object?>(_session.ReadStatusData(request));
            });
        Add("compare", "Compare analyze versions using stored evidence.", [run], run,
            (_, request) => Task.FromResult<object?>(_session.Compare(request)));
        Add("observe", "Observe commander-categories, discover, candidates, spellbook, cutlab, manabase, bracket, analysis, compare, diff, category-suggest, goldfish, or swap-test on stored revisions.",
            [run, revisionOrTool, tool, role, against, observeRevision, previewInput], run,
            (context, request) =>
            {
                var first = context.ParseResult.GetValueForArgument(revisionOrTool);
                var optionRevision = context.ParseResult.GetValueForOption(observeRevision);
                var positionalTool = optionRevision is null ? context.ParseResult.GetValueForArgument(tool) : null;
                // Why: System.CommandLine beta4 can bind the second token to both positional arguments.
                if (optionRevision is null
                    ? positionalTool is null
                    : context.ParseResult.CommandResult.Tokens.Count(token => token.Type == TokenType.Argument) != 2)
                {
                    throw new AgentCommandException("Use observe with a positional revision ID or supply --revision with the tool.");
                }

                return _session.ObserveAsync(request, positionalTool ?? first, ReadId(optionRevision ?? first, "revisionId"),
                    context.ParseResult.GetValueForOption(role), context.GetCancellationToken(),
                    context.ParseResult.GetValueForOption(against), context.ParseResult.GetValueForOption(previewInput));
            });
        Add("discover", "Discover cards for a role on a stored revision.", [run, revision, role], run,
            (context, request) => _session.ObserveAsync(request, AgentObservationSession.Discover,
                ReadId(context, revision), context.ParseResult.GetValueForOption(role), context.GetCancellationToken()));
        Add("import", "Read a user-authorized analyze deck from stdin.", [run, importAuthorization], run,
            (context, request) => _session.ImportAsync(request, context.ParseResult.GetValueForOption(importAuthorization),
                context.GetCancellationToken()));
        Add("preview", "Evaluate a typed change set from stdin or --input <name>.", [run, previewInput], run,
            (context, request) => _session.PreviewAsync(request, context.ParseResult.GetValueForOption(previewInput),
                context.GetCancellationToken()));
        Add("apply", "Apply a stored preview.", [run, preview, expectedPreviewHash], run,
            (context, request) => Task.FromResult<object?>(_session.Apply(request, context.ParseResult.GetValueForArgument(preview),
                context.ParseResult.GetValueForOption(expectedPreviewHash))), ownerOnly: true);
        Add("reject", "Reject a stored preview with a textual rationale.", [run, preview, expectedPreviewHash, rationale], run,
            (context, request) => Task.FromResult<object?>(_session.Reject(request, context.ParseResult.GetValueForArgument(preview),
                context.ParseResult.GetValueForArgument(rationale), context.ParseResult.GetValueForOption(expectedPreviewHash))), ownerOnly: true);
        Add("rollback", "Restore an ancestor of the current revision.", [run, expected, target, authorization], run,
            (context, request) => Task.FromResult<object?>(_session.Rollback(request, ReadId(context, expected), ReadId(context, target),
                context.ParseResult.GetValueForOption(authorization))), ownerOnly: true);
        Add("ruling", "List or save card rulings from stdin or --input <name>.", [run, previewInput], run,
            (context, request) => _session.RulingAsync(request, context.ParseResult.GetValueForOption(previewInput),
                context.GetCancellationToken()));
        Add("finish", "Finalize from stored evidence and report the selected deck.", [run], run,
            (_, request) => Task.FromResult<object?>(_session.Finish(request)), ownerOnly: true);
    }

    private void Add(string name, string description, IReadOnlyList<Symbol> symbols, Argument<string>? run,
        Func<InvocationContext, Request, Task<object?>> action, bool ownerOnly = false)
    {
        var command = new Command(name, description);
        foreach (var symbol in symbols)
        {
            if (symbol is Option option)
            {
                command.AddOption(option);
            }
            else
            {
                command.AddArgument((Argument)symbol);
            }
        }

        command.SetHandler(async (InvocationContext context) =>
            context.ExitCode = await ExecuteAsync(name, context, run, action, ownerOnly));
        AddCommand(command);
    }

    private async Task<int> ExecuteAsync(string name, InvocationContext context, Argument<string>? run,
        Func<InvocationContext, Request, Task<object?>> action, bool ownerOnly)
    {
        var request = new Request();
        object? data = null;
        object? error = null;
        object? status = null;
        var exitCode = AgentCommandExitCodes.Ok;
        try
        {
            if (ownerOnly)
            {
                _session.RequireOwner(verb: name);
            }

            if (run is not null)
            {
                request.RunId = ReadId(context, run).ToString("D");
                request.State = _session.Open(request.RunId);
            }

            data = await action(context, request);
        }
        catch (AgentCommandException exception)
        {
            data = request.FailureData;
            error = new { Code = exception.Code?.ToString() ?? "MalformedInput", exception.Message };
            exitCode = exception.Code switch
            {
                null => AgentCommandExitCodes.MalformedInput,
                AgentErrorCode.BudgetExhausted or AgentErrorCode.DeadlineExpired => AgentCommandExitCodes.Exhausted,
                AgentErrorCode.UnsupportedGoal or AgentErrorCode.UnsupportedRoleCountSubject => AgentCommandExitCodes.Rejected,
                _ => AgentCommandExitCodes.Rejected
            };
        }
        catch (JsonException)
        {
            error = new
            {
                Code = "MalformedInput",
                Message = "JSON does not match the command input schema."
            };
            exitCode = AgentCommandExitCodes.MalformedInput;
        }
        catch (Exception exception)
        {
            await _stderr.WriteLineAsync($"Agent command failed ({exception.GetType().Name}).");
            error = new
            {
                Code = "ExecutionFailure",
                Message = "The agent command could not complete."
            };
            exitCode = AgentCommandExitCodes.ExecutionFailure;
        }

        if (request.State is not null)
        {
            status = _session.DescribeStatus(request);
        }

        return await WriteAsync(name, request, data, status, error, exitCode);
    }

    private async Task<int> WriteAsync(string command, Request request, object? data, object? status, object? error, int exitCode)
    {
        var reply = new
        {
            SchemaVersion = 1,
            Command = command,
            Ok = exitCode == AgentCommandExitCodes.Ok,
            request.RunId,
            RevisionId = request.RevisionId ?? request.State?.CurrentRevisionId,
            request.BaseRevisionId,
            request.PreviewId,
            Data = data,
            Status = status,
            Error = error
        };
        if (request.Warnings.Count > 0)
        {
            var replyWithWarnings = JsonSerializer.SerializeToNode(reply, AgentCommandJson.Output)!.AsObject();
            replyWithWarnings["warnings"] = JsonSerializer.SerializeToNode(request.Warnings, AgentCommandJson.Output);
            await _stdout.WriteLineAsync(replyWithWarnings.ToJsonString(AgentCommandJson.Output));
        }
        else
        {
            await _stdout.WriteLineAsync(JsonSerializer.Serialize(reply, AgentCommandJson.Output));
        }

        return exitCode;
    }

    private static Guid ReadId(InvocationContext context, Argument<string> argument) =>
        ReadId(context.ParseResult.GetValueForArgument(argument), argument.Name);

    private static Guid ReadId(string value, string name)
    {
        if (!Guid.TryParseExact(value, "D", out var id) || id == Guid.Empty)
        {
            throw new AgentCommandException($"A nonempty GUID is required for {name}.");
        }

        return id;
    }

    internal sealed class Request
    {
        internal string? RunId { get; set; }
        internal Guid? RevisionId { get; set; }
        internal Guid? BaseRevisionId { get; set; }
        internal string? PreviewId { get; set; }
        internal AgentRunState? State { get; set; }
        internal bool IncludeContext { get; set; }
        internal object? FailureData { get; set; }
        internal List<string> Warnings { get; } = [];
    }
}
