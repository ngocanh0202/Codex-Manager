using System.Collections;
using System.Text;

namespace Cxm.Core.Terminal;

internal static class CommandLine
{
    /// <summary>Quotes arguments so that CommandLineToArgvW gives back exactly the same values.</summary>
    public static string Build(string executable, IEnumerable<string> arguments)
    {
        var line = new StringBuilder().Append('"').Append(executable).Append('"');
        foreach (var argument in arguments) Append(line.Append(' '), argument);
        return line.ToString();
    }

    private static void Append(StringBuilder line, string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\n\v\"") < 0)
        {
            line.Append(argument);
            return;
        }
        line.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\') { backslashes++; continue; }
            line.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        line.Append('\\', backslashes * 2).Append('"');
    }

    /// <summary>Current environment plus overrides, as the sorted double-null-terminated block Windows expects.</summary>
    public static char[]? EnvironmentBlock(IReadOnlyDictionary<string, string>? overrides)
    {
        if (overrides is null) return null;
        var merged = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            merged[(string)entry.Key] = (string?)entry.Value ?? "";
        foreach (var (key, value) in overrides) merged[key] = value;
        var block = new StringBuilder();
        foreach (var (key, value) in merged) block.Append(key).Append('=').Append(value).Append('\0');
        return block.Append('\0').ToString().ToCharArray();
    }
}
