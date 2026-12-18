namespace ServicesChecker.Domain.Entities;

/// <summary>
/// An error or warning as a code with arguments. The text is produced by the presentation layer:
/// the UI from resources, the MCP server in English. Two messages are equal when the code and every
/// argument are equal.
/// </summary>
public sealed record OperationMessage(string Code, IReadOnlyList<string> Arguments)
{
    public OperationMessage(string code, params string[] arguments) : this(code, (IReadOnlyList<string>)arguments)
    {
    }

    public bool Equals(OperationMessage? other) =>
        other is not null && Code == other.Code && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Code);
        foreach (var argument in Arguments)
            hash.Add(argument);
        return hash.ToHashCode();
    }

    public override string ToString() => Arguments.Count == 0 ? Code : $"{Code}({string.Join(", ", Arguments)})";
}
