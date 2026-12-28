using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tools;

// A tool of the MCP server, with the arguments to use when the model leaves them out.
public sealed record QueryTool(AIFunction Function, IReadOnlyDictionary<string, object?> DefaultArguments);
