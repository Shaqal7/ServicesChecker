namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Line difference of a compared file in a unified-diff-like form without context lines: a header
/// <c>@@ -start,count +start,count @@</c> per hunk, then the removed lines (<c>-</c>, installed file) and the added
/// lines (<c>+</c>, package file). Lines compare ordinally.
/// </summary>
public static class LineDiff
{
    // Above this many cells of the longest-common-subsequence table the changed middle is shown as one hunk.
    private const long MaxTableCells = 4_000_000;

    /// <summary>Appended to a line shortened to <c>maxLineLength</c> characters.</summary>
    public const string CutMarker = "...";

    /// <returns>
    /// At most <paramref name="maxLines"/> lines, each removed or added line longer than <paramref name="maxLineLength"/>
    /// characters cut to that length plus <see cref="CutMarker"/>, and whether lines were left out or cut.
    /// </returns>
    public static (IReadOnlyList<string> Lines, bool Truncated) Compute(
        IReadOnlyList<string> installed, IReadOnlyList<string> package, int maxLines, int maxLineLength = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(package);

        var prefix = 0;
        while (prefix < installed.Count && prefix < package.Count && installed[prefix] == package[prefix])
            prefix++;
        var suffix = 0;
        while (suffix < installed.Count - prefix && suffix < package.Count - prefix
               && installed[installed.Count - 1 - suffix] == package[package.Count - 1 - suffix])
            suffix++;

        var oldMiddle = installed.Skip(prefix).Take(installed.Count - prefix - suffix).ToList();
        var newMiddle = package.Skip(prefix).Take(package.Count - prefix - suffix).ToList();
        var edits = (long)oldMiddle.Count * newMiddle.Count <= MaxTableCells
            ? EditScript(oldMiddle, newMiddle)
            : oldMiddle.Select(_ => Edit.Delete).Concat(newMiddle.Select(_ => Edit.Insert)).ToList();

        var lines = new List<string>();
        int oldPos = prefix, newPos = prefix, oldIndex = 0, newIndex = 0;
        for (var i = 0; i < edits.Count;)
        {
            if (edits[i] == Edit.Equal)
            {
                oldPos++;
                newPos++;
                oldIndex++;
                newIndex++;
                i++;
                continue;
            }

            var removed = new List<string>();
            var added = new List<string>();
            for (; i < edits.Count && edits[i] != Edit.Equal; i++)
            {
                if (edits[i] == Edit.Delete)
                    removed.Add(oldMiddle[oldIndex++]);
                else
                    added.Add(newMiddle[newIndex++]);
            }

            var oldStart = removed.Count > 0 ? oldPos + 1 : oldPos;
            var newStart = added.Count > 0 ? newPos + 1 : newPos;
            lines.Add($"@@ -{oldStart},{removed.Count} +{newStart},{added.Count} @@");
            lines.AddRange(removed.Select(l => "-" + l));
            lines.AddRange(added.Select(l => "+" + l));
            oldPos += removed.Count;
            newPos += added.Count;
        }

        var limit = Math.Max(0, maxLines);
        var truncated = lines.Count > limit;
        var width = Math.Max(1, maxLineLength);
        var kept = lines.Take(limit).Select(l =>
        {
            if (l.Length <= width || l.StartsWith("@@", StringComparison.Ordinal))
                return l;
            truncated = true;
            return string.Concat(l.AsSpan(0, width), CutMarker);
        }).ToList();
        return (kept, truncated);
    }

    private enum Edit
    {
        Equal,
        Delete,
        Insert
    }

    /// <summary>Shortest edit script from the longest common subsequence, deletions before insertions.</summary>
    private static List<Edit> EditScript(List<string> oldLines, List<string> newLines)
    {
        int n = oldLines.Count, m = newLines.Count;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = oldLines[i] == newLines[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        }

        var edits = new List<Edit>(n + m);
        int a = 0, b = 0;
        while (a < n || b < m)
        {
            if (a < n && b < m && oldLines[a] == newLines[b])
            {
                edits.Add(Edit.Equal);
                a++;
                b++;
            }
            else if (b >= m || (a < n && lcs[a + 1, b] >= lcs[a, b + 1]))
            {
                edits.Add(Edit.Delete);
                a++;
            }
            else
            {
                edits.Add(Edit.Insert);
                b++;
            }
        }

        return edits;
    }
}
