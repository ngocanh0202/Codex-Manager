namespace Cxm.Core.Sessions;

/// <summary>Turns the arguments Codex was started with into arguments that reopen the same session.</summary>
public static class ResumeArguments
{
    // Options of "codex resume" in 0.180.0. "Keep" is false for options that only belong to the first start.
    private static readonly Dictionary<string, (bool HasValue, bool Keep)> Options = new()
    {
        ["-c"] = (true, true), ["--config"] = (true, true), ["--enable"] = (true, true), ["--disable"] = (true, true),
        ["--remote"] = (true, true), ["--remote-auth-token-env"] = (true, true), ["--strict-config"] = (false, true),
        ["-m"] = (true, true), ["--model"] = (true, true), ["--oss"] = (false, true), ["--local-provider"] = (true, true),
        ["-p"] = (true, true), ["--profile"] = (true, true), ["-s"] = (true, true), ["--sandbox"] = (true, true),
        ["--approve-for-me"] = (false, true), ["--dangerously-bypass-approvals-and-sandbox"] = (false, true),
        ["--dangerously-bypass-hook-trust"] = (false, true), ["-C"] = (true, true), ["--cd"] = (true, true),
        ["--add-dir"] = (true, true), ["-a"] = (true, true), ["--ask-for-approval"] = (true, true),
        ["--search"] = (false, true), ["--no-alt-screen"] = (false, true),
        ["--no-daemon"] = (false, false), ["--last"] = (false, false), ["--all"] = (false, false),
        ["--include-non-interactive"] = (false, false), ["-i"] = (true, false), ["--image"] = (true, false),
    };

    // Subcommands that are not an interactive session.
    private static readonly HashSet<string> OtherCommands =
        ["exec", "e", "review", "login", "logout", "mcp", "app-server", "apply", "a", "cloud", "sandbox", "debug", "doctor", "fork", "features", "completion", "update"];

    /// <summary>False for commands like "codex exec", which this tool only passes on.</summary>
    public static bool IsInteractive(IReadOnlyList<string> arguments) => arguments.Count == 0 || !OtherCommands.Contains(arguments[0]);

    /// <summary>
    /// Null when the session cannot be reopened safely. An unknown option is never dropped silently,
    /// because it could be the one that restricts what Codex may do.
    /// </summary>
    public static IReadOnlyList<string>? Build(IReadOnlyList<string> original, string? sessionId)
    {
        if (sessionId is null || !IsInteractive(original)) return null;
        List<string> result = ["resume", sessionId];
        for (var i = original is ["resume", ..] ? 1 : 0; i < original.Count; i++)
        {
            var argument = original[i];
            if (argument == "--") break;
            if (!argument.StartsWith('-') || argument == "-") continue; // the first prompt or the old session id: never sent again
            var equals = argument.StartsWith("--", StringComparison.Ordinal) ? argument.IndexOf('=') : -1;
            if (!Options.TryGetValue(equals < 0 ? argument : argument[..equals], out var option)) return null;
            var takesNext = option.HasValue && equals < 0;
            if (takesNext && i + 1 >= original.Count) return null;
            if (option.Keep) result.Add(argument);
            if (!takesNext) continue;
            i++;
            if (option.Keep) result.Add(original[i]);
        }
        return result;
    }

    /// <summary>The model named by -m, if any.</summary>
    public static string? Model(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count && arguments[i] != "--"; i++)
        {
            if (arguments[i] is "-m" or "--model") return i + 1 < arguments.Count ? arguments[i + 1] : null;
            if (arguments[i].StartsWith("--model=", StringComparison.Ordinal)) return arguments[i]["--model=".Length..];
        }
        return null;
    }

    /// <summary>True when the user already decided the model, directly or through a profile or provider.</summary>
    public static bool ChoosesModel(IReadOnlyList<string> arguments)
    {
        if (Model(arguments) is not null) return true;
        for (var i = 0; i < arguments.Count && arguments[i] != "--"; i++)
        {
            if (arguments[i] is "--oss" or "-p" or "--profile" || arguments[i].StartsWith("--profile=", StringComparison.Ordinal)) return true;
            var setting = arguments[i] is "-c" or "--config" ? arguments.ElementAtOrDefault(i + 1)
                : arguments[i].StartsWith("--config=", StringComparison.Ordinal) ? arguments[i]["--config=".Length..] : null;
            if (setting?.Split('=')[0].Trim() is "model" or "model_provider") return true;
        }
        return false;
    }

    public static IReadOnlyList<string> WithModel(IReadOnlyList<string> arguments, string model)
    {
        var result = new List<string>();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] == "--") return [.. result, "-m", model, .. arguments.Skip(i)]; // the rest is the prompt
            if (arguments[i] is "-m" or "--model") { i++; continue; }
            if (!arguments[i].StartsWith("--model=", StringComparison.Ordinal)) result.Add(arguments[i]);
        }
        return [.. result, "-m", model];
    }
}
