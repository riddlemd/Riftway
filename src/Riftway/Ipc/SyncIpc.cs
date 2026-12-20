using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Riftway.Cef;
using Riftway.Cef.Interop;

namespace Riftway;

/// <summary>A reply to one <c>ipcRenderer.sendSync</c>: the value an IPC listener set, or Electron's error once the
/// message is dropped without one.</summary>
internal sealed class SyncReply
{
    private readonly TaskCompletionSource<string> _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<string> Sent => _sent.Task;

    public bool Send(JsonNode? value) => _sent.TrySetResult(new JsonObject { ["value"] = value?.DeepClone() }.ToJsonString());

    // Electron's ReplyChannel::EnsureReplySent, when the event is collected with no reply.
    public void NeverSent() => _sent.TrySetResult(new JsonObject { ["error"] = "reply was never sent" }.ToJsonString());
}

// Sends Electron's "reply was never sent" when the event holding it is collected, as Electron does on V8 GC.
internal sealed class SyncReplySentinel(SyncReply reply)
{
    ~SyncReplySentinel() => reply.NeverSent();
}

/// <summary>Synchronous page-to-main messages. CEF has no synchronous channel from a page, so Riftway's preload sends a
/// synchronous XHR to a private secure scheme, which a handler here answers after the IPC listeners have run. A
/// document is known by a secret it registered over the asynchronous channel first.</summary>
internal static class SyncIpc
{
    internal const string Scheme = "riftway-ipc";

    // Standard, secure, CORS and fetch: a sync XHR from any page's isolated world can reach it without mixed content.
    internal static CustomScheme Registration => new(Scheme, (int)(cef_scheme_options_t.CEF_SCHEME_OPTION_STANDARD | cef_scheme_options_t.CEF_SCHEME_OPTION_SECURE
        | cef_scheme_options_t.CEF_SCHEME_OPTION_CORS_ENABLED | cef_scheme_options_t.CEF_SCHEME_OPTION_FETCH_ENABLED | cef_scheme_options_t.CEF_SCHEME_OPTION_CSP_BYPASSING));

    private static readonly ConcurrentDictionary<string, TaskCompletionSource<(WebContents Page, int Context)>> s_documents = new(StringComparer.Ordinal);
    private static readonly object s_gate = new();
    private static SchemeHandlerFactory? s_factory;

    // The file-path route waits this long for a secret's `sync-hello` to be handled, for at most this many requests per page,
    // so one page spraying made-up secrets cannot make another page's early call give up at once.
    internal static TimeSpan FilePathWait { get; set; } = TimeSpan.FromSeconds(2);
    internal static int MaxFilePathWaitersPerPage { get; set; } = 8;
    private static readonly Dictionary<WebContents, int> s_filePathWaiters = new(ReferenceEqualityComparer.Instance);

    internal static int FilePathWaitersFor(WebContents page)
    {
        lock (s_filePathWaiters) return s_filePathWaiters.GetValueOrDefault(page);
    }

    private static bool TryEnterWait(WebContents page)
    {
        lock (s_filePathWaiters)
        {
            var count = s_filePathWaiters.GetValueOrDefault(page);
            if (count >= MaxFilePathWaitersPerPage) return false;
            s_filePathWaiters[page] = count + 1;
            return true;
        }
    }

    private static void LeaveWait(WebContents page)
    {
        lock (s_filePathWaiters)
        {
            var count = s_filePathWaiters[page] - 1;
            if (count == 0) s_filePathWaiters.Remove(page);
            else s_filePathWaiters[page] = count;
        }
    }

    // Swapped on every Register, so a waiter that read it before checking cannot miss a registration.
    private static TaskCompletionSource s_registered = NewSignal();
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static SchemeHandlerFactory Factory => s_factory ??= new SchemeHandlerFactory(HandleAsync);

    // UI thread: a document's isolated world announced its secret.
    internal static void Register(string secret, WebContents page, int context)
    {
        lock (s_gate)
        {
            Pending(secret).TrySetResult((page, context));
            Interlocked.Exchange(ref s_registered, NewSignal()).TrySetResult();
        }
    }

    // UI thread: the document is gone, and with it the secrets it registered.
    internal static void Forget(WebContents page, int? context)
    {
        foreach (var (secret, pending) in s_documents)
            if (pending.Task.IsCompletedSuccessfully && ReferenceEquals(pending.Task.Result.Page, page) && (context is null || pending.Task.Result.Context == context))
                s_documents.TryRemove(secret, out _);
    }

    internal static TaskCompletionSource<(WebContents Page, int Context)> Pending(string secret)
        => s_documents.GetOrAdd(secret, _ => new TaskCompletionSource<(WebContents, int)>(TaskCreationOptions.RunContinuationsAsynchronously));

    internal static bool IsRegistered(string secret) => s_documents.TryGetValue(secret, out var entry) && entry.Task.IsCompletedSuccessfully;

    internal static int DocumentCount => s_documents.Count;

    internal static bool ForgetIfUnregistered(string secret)
    {
        // Under the lock Register takes, so a document cannot register between the check and the removal.
        lock (s_gate)
        {
            if (!s_documents.TryGetValue(secret, out var entry) || entry.Task.IsCompleted) return false;
            return s_documents.TryRemove(new KeyValuePair<string, TaskCompletionSource<(WebContents Page, int Context)>>(secret, entry));
        }
    }

    // The preload's async sync-hello can trail its first file-path call, so wait briefly, but never create an entry for
    // the secret and never let a page spraying unknown secrets queue more than its cap.
    private static async Task<(WebContents Page, int Context)?> WaitForRegistration(string secret, WebContents requester, CancellationToken token)
    {
        var signal = Volatile.Read(ref s_registered);
        if (RegisteredEntry(secret) is { } now) return now;
        if (!TryEnterWait(requester)) return null;
        try
        {
            using var timeout = new CancellationTokenSource(FilePathWait);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            while (true)
            {
                try { await signal.Task.WaitAsync(linked.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !token.IsCancellationRequested) { return null; }
                signal = Volatile.Read(ref s_registered);
                if (RegisteredEntry(secret) is { } found) return found;
            }
        }
        finally { LeaveWait(requester); }
    }

    private static (WebContents Page, int Context)? RegisteredEntry(string secret)
        => s_documents.TryGetValue(secret, out var entry) && entry.Task.IsCompletedSuccessfully ? entry.Task.Result : null;

    internal static bool IsFilePathRoute(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.AbsolutePath == "/file-path";

    // The secret travels in the form, not the URL, which Chromium prints in console errors that reach the host's logs.
    // The preload appends it before the File, so the first such part is its own.
    internal static string? FilePathSecret(ProtocolRequest request)
    {
        const string Field = "name=\"secret\"\r\n\r\n";
        var body = request.BodyText;
        var start = body?.IndexOf(Field, StringComparison.Ordinal) ?? -1;
        if (body is null || start < 0) return null;
        start += Field.Length;
        var end = body.IndexOf("\r\n", start, StringComparison.Ordinal);
        return end < 0 ? null : body[start..end];
    }

    // A File the page uploads reaches the handler as a file element only while the OS file backs it, which is how
    // webUtils.getPathForFile tells it from a Blob built in script.
    internal static string FilePathReply(IReadOnlyList<string> uploadFiles)
        => new JsonObject { ["path"] = uploadFiles.Count == 1 ? uploadFiles[0] : "" }.ToJsonString();

    internal static async Task<ProtocolResponse> HandleAsync(ProtocolRequest request, CancellationToken token)
    {
        if (IsFilePathRoute(request.Url))
        {
            if (request.Method != "POST") return Answer(405, "");
            // No page means a service worker, DevTools or a removed browser, none of which may ask for a path.
            if (request.Page is not { } requester || FilePathSecret(request) is not { } fileSecret
                || await WaitForRegistration(fileSecret, requester, token).ConfigureAwait(false) is not { } owner) return Answer(403, "");
            // A secret is only good from the page that registered it.
            return ReferenceEquals(requester, owner.Page) ? Answer(200, FilePathReply(request.UploadFiles)) : Answer(403, "");
        }

        // Only the preload's POST carries a body.
        if (request.BodyText is not { } body) return Answer(405, "");
        string secret, channel;
        JsonElement[] args;
        try
        {
            using var message = JsonDocument.Parse(body);
            secret = message.RootElement.GetProperty("secret").GetString()!;
            channel = message.RootElement.GetProperty("ch").GetString()!;
            args = [.. message.RootElement.GetProperty("args").EnumerateArray().Select(a => a.Clone())];
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return Answer(400, ""); }

        // The secret travels over DevTools and this request over the network service, so it may not have arrived yet.
        var pending = Pending(secret);
        try { await pending.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            // A cancelled wait leaves the entry as a timed-out one does; only an unregistered entry goes.
            ForgetIfUnregistered(secret);
            if (e is OperationCanceledException) throw;
            return Answer(403, "");
        }
        var (page, context) = pending.Task.Result;
        var reply = CefThread.InvokeOnUi(() => page.DispatchSync(context, channel, args));
        return Answer(200, await reply.ConfigureAwait(false));
    }

    // Any origin: the request comes from the page's isolated world, whose origin is the page's.
    private static ProtocolResponse Answer(int status, string json) => new()
    {
        StatusCode = status,
        ContentType = "application/json; charset=utf-8",
        Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json), writable: false),
        Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*", ["Cache-Control"] = "no-store" },
    };
}
