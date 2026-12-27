// Stands in for the Codex CLI in tests. Behaviour comes from "fake.json" in a folder above CODEX_HOME.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
if (args is ["--version"]) { Console.WriteLine("codex-cli 0.180.0"); return 0; }

var home = Environment.GetEnvironmentVariable("CODEX_HOME") ?? throw new InvalidOperationException("CODEX_HOME is not set");
var root = new DirectoryInfo(home);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "fake.json"))) root = root.Parent;
if (root is null) throw new InvalidOperationException("fake.json not found");
var script = JsonNode.Parse(ReadShared(Path.Combine(root.FullName, "fake.json")))!;
var authFile = Path.Combine(home, "auth.json");
Log("start");

return args.FirstOrDefault() switch
{
    "login" => Login(),
    "app-server" => AppServer(),
    _ => Interactive(),
};

int Login()
{
    if (script["loginHangs"]?.GetValue<bool>() == true) Thread.Sleep(Timeout.Infinite);
    if (script["loginAuth"]?.GetValue<string>() is not { } auth) return 1;
    File.WriteAllText(authFile, auth);
    return 0;
}

int AppServer()
{
    var user = User();
    while (Console.ReadLine() is { } line)
    {
        var request = JsonNode.Parse(line)!;
        if (request["id"] is not { } id) continue;
        var method = request["method"]!.GetValue<string>();
        var answer = new JsonObject { ["id"] = id.DeepClone() };
        switch (method)
        {
            case "initialize":
                Console.WriteLine("""{"method":"remoteControl/status/changed","params":{}}""");
                answer["result"] = new JsonObject();
                break;
            case "account/rateLimits/read":
                Thread.Sleep(script["quotaDelayMs"]?.GetValue<int>() ?? 0);
                var quota = script["quotas"]?[user];
                if (quota?.GetValueKind() == JsonValueKind.String && quota.GetValue<string>() == "hang") Thread.Sleep(Timeout.Infinite);
                if (script["rotateTokens"]?.GetValue<bool>() == true) RotateToken();
                if (quota?.GetValueKind() == JsonValueKind.String)
                    answer["error"] = new JsonObject { ["code"] = -32603, ["message"] = quota.GetValue<string>() };
                else answer["result"] = quota?.DeepClone();
                break;
            case "model/list":
                var models = script["models"]?[user]?.AsArray().Select(m => m!.GetValue<string>()).ToArray() ?? ["model-a"];
                answer["result"] = new JsonObject
                {
                    ["data"] = new JsonArray([.. models.Select((m, i) => (JsonNode)new JsonObject { ["id"] = m, ["model"] = m, ["isDefault"] = i == 0 })]),
                    ["nextCursor"] = null,
                };
                break;
            default:
                answer["error"] = new JsonObject { ["code"] = -32601, ["message"] = "unknown method" };
                break;
        }
        Console.WriteLine(answer.ToJsonString());
    }
    return 0;
}

void RotateToken()
{
    var auth = JsonNode.Parse(File.ReadAllText(authFile))!;
    auth["tokens"]!["refresh_token"] = $"SECRET-rotated-{Environment.ProcessId}";
    File.WriteAllText(authFile, auth.ToJsonString());
}

int Interactive()
{
    var user = User();
    var directory = Path.Combine(home, "sessions", "2026", "12", "27");
    Directory.CreateDirectory(directory);
    var resumed = args is ["resume", { } known, ..] && !known.StartsWith('-') ? known : null;
    if (args.FirstOrDefault() == "resume" && resumed is null)
    {
        // The session list: the test decides which one the user picks, if any.
        if (script["picks"]?.GetValue<string>() is not { } picked) { Console.WriteLine("picking"); Thread.Sleep(Timeout.Infinite); return 0; }
        resumed = picked;
    }
    var id = resumed ?? Guid.NewGuid().ToString();
    var file = Directory.GetFiles(directory, $"*{id}.jsonl").FirstOrDefault() ?? Path.Combine(directory, $"rollout-{DateTime.Now:yyyy-MM-ddTHH-mm-ss}-{id}.jsonl");
    if (resumed is null) Append(file, new JsonObject { ["type"] = "session_meta", ["payload"] = new JsonObject { ["id"] = id, ["cwd"] = Environment.CurrentDirectory, ["originator"] = "codex-tui", ["thread_source"] = "user" } });

    // The real Codex keeps the file of every conversation open.
    var open = new List<FileStream>();
    if (script["keepsFilesOpen"]?.GetValue<bool>() == true) open.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    var turn = Guid.NewGuid().ToString();
    var modelAt = Array.IndexOf(args, "-m");
    var model = modelAt >= 0 ? args[modelAt + 1] : script["sessionModel"]?.GetValue<string>() ?? "model-a";
    Thread.Sleep(script["turnDelayMs"]?.GetValue<int>() ?? 0);
    Event(new() { ["type"] = "task_started", ["turn_id"] = turn });
    Append(file, new JsonObject { ["type"] = "turn_context", ["payload"] = new JsonObject { ["turn_id"] = turn, ["model"] = model } });
    Thread.Sleep(script["turnLengthMs"]?.GetValue<int>() ?? 0);
    var limited = script["limited"]?.AsArray().Any(u => u!.GetValue<string>() == user) == true;
    Event(new()
    {
        ["type"] = "task_complete", ["turn_id"] = turn,
        ["error"] = limited ? new JsonObject { ["message"] = "limit", ["codex_error_info"] = "usage_limit_exceeded" } : null,
    });
    Log("turn-done");
    if (resumed is null && script["startsNew"]?.GetValue<bool>() == true)
    {
        // The user types /new and works on until the quota runs out.
        id = Guid.NewGuid().ToString();
        file = Path.Combine(directory, $"rollout-{DateTime.Now:yyyy-MM-ddTHH-mm-ss}-{id}.jsonl");
        Append(file, new JsonObject { ["type"] = "session_meta", ["payload"] = new JsonObject { ["id"] = id, ["cwd"] = Environment.CurrentDirectory, ["originator"] = "codex-tui", ["thread_source"] = "user" } });
        open.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        Event(new() { ["type"] = "task_started", ["turn_id"] = "2" });
        Thread.Sleep(1500);
        Event(new() { ["type"] = "task_complete", ["turn_id"] = "2", ["error"] = new JsonObject { ["message"] = "limit", ["codex_error_info"] = "usage_limit_exceeded" } });
        Log("new-done");
    }
    Console.WriteLine($"ready {user}");
    if (!limited && script["exitCode"]?.GetValue<int>() is { } exitCode) return exitCode;
    Thread.Sleep(script["closesAfterMs"]?.GetValue<int>() ?? Timeout.Infinite);
    GC.KeepAlive(open);
    return 0;

    void Event(JsonObject payload) => Append(file, new JsonObject { ["type"] = "event_msg", ["payload"] = payload });
}

string User()
{
    if (!File.Exists(authFile)) return "";
    var body = JsonNode.Parse(ReadShared(authFile))!["tokens"]!["id_token"]!.GetValue<string>().Split('.')[1].Replace('-', '+').Replace('_', '/');
    var claims = JsonNode.Parse(Convert.FromBase64String(body.PadRight((body.Length + 3) / 4 * 4, '=')))!;
    return claims["https://api.openai.com/auth"]!["chatgpt_user_id"]!.GetValue<string>();
}

void Log(string what)
{
    var entry = new JsonObject
    {
        ["event"] = what, ["pid"] = Environment.ProcessId, ["user"] = User(), ["home"] = home, ["cwd"] = Environment.CurrentDirectory,
        ["args"] = new JsonArray([.. args.Select(a => (JsonNode)a)]),
    };
    Append(Path.Combine(root!.FullName, "fake.log"), entry);
}

static void Append(string path, JsonObject line)
{
    for (var attempt = 0; ; attempt++)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete); // one writer at a time, or lines get lost
            stream.Write(Encoding.UTF8.GetBytes(line.ToJsonString() + "\n"));
            return;
        }
        catch (IOException) when (attempt < 50) { Thread.Sleep(10); }
    }
}

static string ReadShared(string path)
{
    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    return new StreamReader(stream).ReadToEnd();
}
