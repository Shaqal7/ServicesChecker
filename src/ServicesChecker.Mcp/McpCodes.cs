namespace ServicesChecker.Mcp;

/// <summary>Codes of the operation log entries written for MCP tool calls.</summary>
public static class McpCodes
{
    /// <summary>Prefix of <c>OperationReport.Operation</c> of a tool call entry: <c>mcp:&lt;tool&gt;</c>.</summary>
    public const string ToolCallPrefix = "mcp:";

    /// <summary>The single step of a tool call entry. Arguments: the call arguments as <c>name=value</c>.</summary>
    public const string StepCall = "mcpCall";

    /// <summary>The call was refused or failed before an operation ran. Arguments: the English error text.</summary>
    public const string ToolError = "mcpToolError";
}
