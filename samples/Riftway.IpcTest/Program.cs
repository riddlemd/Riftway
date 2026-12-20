using System.Text.Json;
using System.Text.Json.Nodes;
using Riftway;

// End-to-end IPC check: the page runs its assertions and reports them; the exit code is the
// number of failures (or -1 when no report arrives), so CI can run it under Xvfb.
var app = RiftwayApp.Create("Riftway.IpcTest");
if (args.Contains("--enable-sandbox")) app.EnableSandbox();
// The page's contextBridge lifetime checks need V8's gc(); Electron apps get it the same way.
app.CommandLine.AppendSwitch("js-flags", "--expose-gc");
var failures = -1;
var filesDir = "";
BrowserWindow? window = null;

IpcMain.Handle("ping", e => JsonValue.Create("pong:" + e.Args[0].GetString()));
IpcMain.Handle("add", e => JsonValue.Create(e.Args[0].GetInt32() + e.Args[1].GetInt32()));
IpcMain.Handle("fail", _ => throw new InvalidOperationException("boom"));
IpcMain.On("subscribe", e => e.Sender.Send("tick", 42));
IpcMain.Handle("report", e =>
{
    // Counted locally and published only once the whole report has been read: a malformed
    // report must leave `failures` at -1 so the fallback below still ends the run.
    var count = 0;
    var lines = new List<string>();
    foreach (var result in e.Args[0].EnumerateArray())
    {
        var pass = result.GetProperty("pass").GetBoolean();
        if (!pass) count++;
        lines.Add($"{(pass ? "PASS" : "FAIL")}  {result.GetProperty("name").GetString()}  [{result.GetProperty("detail").GetString()}]");
    }
    lines.ForEach(Console.WriteLine);
    failures = count;
    window?.Close();
    return null;
});

IpcMain.Handle("attach-files", async (_, _) =>
{
    var dir = filesDir = Directory.CreateTempSubdirectory("riftway-webutils-").FullName;
    var picked = Path.Combine(dir, "picked.txt");
    var dropped = Path.Combine(dir, "dropped.txt");
    File.WriteAllText(picked, "picked");
    File.WriteAllText(dropped, "dropped");
    var debug = window!.WebContents.Debugger;
    if (!debug.IsAttached()) debug.Attach();
    var root = await debug.SendCommandAsync("DOM.getDocument");
    var input = await debug.SendCommandAsync("DOM.querySelector", new JsonObject { ["nodeId"] = root!["root"]!["nodeId"]!.GetValue<int>(), ["selector"] = "#picker" });
    await debug.SendCommandAsync("DOM.setFileInputFiles", new JsonObject { ["nodeId"] = input!["nodeId"]!.GetValue<int>(), ["files"] = new JsonArray(picked) });
    foreach (var type in new[] { "dragEnter", "dragOver", "drop" })
        await debug.SendCommandAsync("Input.dispatchDragEvent", new JsonObject
        {
            ["type"] = type, ["x"] = 50, ["y"] = 50,
            ["data"] = new JsonObject { ["items"] = new JsonArray(), ["files"] = new JsonArray(dropped), ["dragOperationsMask"] = 1 },
        });
    return (JsonNode?)new JsonArray(picked, dropped);
});

app.Ready += (_, _) =>
{
    var web = Path.Combine(AppContext.BaseDirectory, "web");
    window = new BrowserWindow(new BrowserWindowOptions
    {
        Title = "Riftway IPC test",
        WebPreferences = new WebPreferences { Preload = Path.Combine(web, "preload.js") },
    });
    window.LoadUrl(new Uri(Path.Combine(web, "index.html")).AbsoluteUri);

    // A page that never reports (broken preload, crash) must still end the run.
    _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ =>
    {
        if (failures < 0)
        {
            Console.WriteLine("FAIL  no report from the page within 30s");
            window.Close();
        }
    }, TaskScheduler.Default);
};

app.Run();
// The files the picked and dropped checks read.
if (filesDir.Length > 0) Directory.Delete(filesDir, recursive: true);
Console.WriteLine(failures < 0 ? "RESULT: no report" : $"RESULT: {failures} failure(s)");
return failures;
