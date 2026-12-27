using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cxm.Core.Codex;

namespace Cxm.Tests;

/// <summary>Controls FakeCodex for one TestHome and reads what it recorded.</summary>
public sealed class Fake(TestHome home)
{
    public static string Executable { get; } = Path.Combine(AppContext.BaseDirectory, "FakeCodex.exe");
    public static CodexLocator Locator { get; } = new(Executable, "");

    public sealed record Entry(string Event, int Pid, string User, string Home, string Cwd, string[] Args);

    public Fake Script(object script)
    {
        var file = Path.Combine(home.Root, "fake.json");
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(script));
        File.Move(file + ".new", file, true);
        return this;
    }

    public static JsonNode Quota(string fixture) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "quota", fixture + ".json")))!;

    public IReadOnlyList<Entry> Log()
    {
        var file = Path.Combine(home.Root, "fake.log");
        if (!File.Exists(file)) return [];
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return [.. new StreamReader(stream, Encoding.UTF8).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<Entry>(line, JsonSerializerOptions.Web)!)];
    }
}
