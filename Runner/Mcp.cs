using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NJFLab.Runner;

/// <summary>
/// Lets agents like Claude use the app that's open, over MCP: one line of JSON for each message, in and out. What they can do is the
/// list in Tools.cs of the app, and the app checks it. This only passes it on.
/// </summary>
static class Mcp
{
    const string App = "http://127.0.0.1:17017/";

    /// <summary>Where the app keeps its projects: next to the code, or in Documents if it was installed.</summary>
    static string Home()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "NJFLab.slnx"))) return Path.Combine(folder.FullName, "Runs");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Porkshop");
    }

    public static async Task<int> Serve()
    {
        string home = Home();
        using var web = new HttpClient { BaseAddress = new(App), Timeout = Timeout.InfiniteTimeSpan };
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true, NewLine = "\n" };
        using var input = new StreamReader(Console.OpenStandardInput());
        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? id = null;
            JsonObject answer;
            try
            {
                var asked = JsonNode.Parse(line) as JsonObject ?? throw new JsonException("Not an object");
                id = asked["id"]?.DeepClone();
                if (id == null) continue; // it only tells us something
                answer = new() { ["result"] = await Answer(web, home, (string?)asked["method"] ?? "", asked["params"] as JsonObject ?? []) };
            }
            catch (JsonException e) { answer = Error(-32700, e.Message); }
            catch (NotSupportedException e) { answer = Error(-32601, e.Message); }
            catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException) { answer = Error(-32603, e.Message); }
            answer["jsonrpc"] = "2.0";
            answer["id"] = id;
            await output.WriteLineAsync(answer.ToJsonString());
        }
        return 0;
    }

    static JsonObject Error(int code, string message) => new() { ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    static async Task<JsonNode> Answer(HttpClient web, string home, string method, JsonObject asked)
    {
        switch (method)
        {
            case "initialize":
                return new JsonObject
                {
                    ["protocolVersion"] = (string?)asked["protocolVersion"] ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "porkshop", ["version"] = "0.1.0" },
                    ["instructions"] = "Porkshop calculates explosions and films them. The program has to be open. Call get_project first. Places are in meters, and y is up.",
                };
            case "ping": return new JsonObject();
            case "tools/list":
                // The app saves its list, so it's also there while the app is closed
                string file = Path.Combine(home, ".tools.json");
                var list = await Send(web, home, HttpMethod.Get, "tools", null) ?? (File.Exists(file) ? JsonNode.Parse(await File.ReadAllTextAsync(file)) : null);
                return new JsonObject { ["tools"] = list ?? new JsonArray() };
            case "tools/call":
                var got = await Send(web, home, HttpMethod.Post, "tool", new() { ["name"] = asked["name"]?.DeepClone(), ["arguments"] = asked["arguments"]?.DeepClone() ?? new JsonObject() });
                var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = (string?)got?["text"] ?? "Porkshop isn't open. Ask the user to start it" });
                if ((string?)got?["jpg"] is { } picture) content.Add(new JsonObject { ["type"] = "image", ["data"] = picture, ["mimeType"] = "image/jpeg" });
                return new JsonObject { ["content"] = content, ["isError"] = (bool?)got?["wrong"] ?? true };
            default: throw new NotSupportedException($"There's no method {method}");
        }
    }

    /// <summary>Null if the app isn't open.</summary>
    static async Task<JsonNode?> Send(HttpClient web, string home, HttpMethod how, string what, JsonObject? body)
    {
        string file = Path.Combine(home, ".key");
        if (!File.Exists(file)) return null;
        using var request = new HttpRequestMessage(how, what);
        request.Headers.Add("X-Porkshop-Key", (await File.ReadAllTextAsync(file)).Trim());
        if (body != null) request.Content = JsonContent.Create(body);
        try
        {
            using var answer = await web.SendAsync(request);
            return JsonNode.Parse(await answer.Content.ReadAsStringAsync());
        }
        catch (HttpRequestException e) when (e.InnerException is System.Net.Sockets.SocketException) { return null; }
    }
}
