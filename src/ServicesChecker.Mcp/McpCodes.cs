namespace ServicesChecker.Mcp;

/// <summary>
/// Codes of the tool call entries the MCP server writes to the operation log. Like every report code they have
/// <c>Operation_</c>/<c>Step_</c>/<c>Message_</c> entries in the UI resources and take only names as arguments.
/// </summary>
public static class McpCodes
{
    /// <summary>Prefix of <c>OperationReport.Operation</c> of a tool call entry: <c>mcp:&lt;tool&gt;</c>.</summary>
    public const string ToolCallPrefix = "mcp:";

    /// <summary>The single step of a tool call entry. Arguments: the call arguments as <c>name=value</c>.</summary>
    public const string StepCall = "mcpCall";

    /// <summary>A package source name outside the configuration. Arguments: name, configured names.</summary>
    public const string UnknownSource = "mcpUnknownSource";

    /// <summary>A deployment name outside the configuration. Arguments: name, configured names.</summary>
    public const string UnknownDeployment = "mcpUnknownDeployment";

    /// <summary>A Windows service name outside the configuration. Arguments: name, configured Windows services.</summary>
    public const string UnknownService = "mcpUnknownService";

    /// <summary>A REST endpoint given to start or stop. Arguments: endpoint, configured Windows services.</summary>
    public const string NotAWindowsService = "mcpNotAWindowsService";

    /// <summary>The server is shutting down and did not run the call. No arguments.</summary>
    public const string ShuttingDown = "mcpShuttingDown";
}
