namespace ServicesChecker.Mcp;

/// <summary>English text of a tool result; <see cref="IsError"/> marks a tool error for the client.</summary>
public sealed record McpToolResult(string Text, bool IsError);
