using System.Text.Json;
using System.Text.Json.Nodes;
using Codec.Steam;

// One JSON object per line in both directions: {"id":1,"op":"assets","apps":[620]} is answered by {"id":1,"apps":{...}}.
var output = new object();
await using var steam = new SteamConnection();
var running = new List<Task>();

while (await Console.In.ReadLineAsync() is { } line)
{
    running.RemoveAll(task => task.IsCompleted);
    running.Add(Answer(line));
}
await Task.WhenAll(running);

async Task Answer(string line)
{
    var answer = new JsonObject();
    try
    {
        var request = JsonNode.Parse(line)!.AsObject();
        answer["id"] = request["id"]?.DeepClone();
        var apps = request["apps"]?.AsArray().Select(app => app!.GetValue<uint>()).ToArray() ?? [];
        answer["apps"] = request["op"]?.GetValue<string>() switch
        {
            "assets" => await StoreAssets.LookUp(steam, apps),
            var other => throw new NotSupportedException($"unknown op {other}"),
        };
    }
    catch (Exception error)
    {
        answer["error"] = error.Message;
    }
    lock (output)
    {
        Console.Out.WriteLine(answer.ToJsonString());
        Console.Out.Flush();
    }
}
