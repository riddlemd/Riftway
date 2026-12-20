using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Riftway.Cef;

namespace Riftway.Tests;

public sealed class SyncIpcFilePathTests
{
    private const string FileUrl = "riftway-ipc://sync/file-path";

    // One page per test, so a request names the page that registered unless the test says otherwise.
    private readonly WebContents _page = NewPage();

    // The multipart body Chromium sends: the secret field as bytes; an OS-backed File arrives as a file element, not bytes.
    private ProtocolRequest FilePathRequest(string? secret, string method = "POST", string url = FileUrl, string[]? files = null, WebContents? page = null, bool noPage = false)
    {
        var body = secret is null ? "--b\r\n" : $"--b\r\nContent-Disposition: form-data; name=\"secret\"\r\n\r\n{secret}\r\n--b\r\n";
        return new ProtocolRequest(url, method, null, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(body), files ?? ["/tmp/a.txt"]) { Page = noPage ? null : page ?? _page };
    }

    [Fact]
    public void FilePathSecret_ReadsTheSecretFromTheFormField()
    {
        // Given a file-path request whose form has a secret field
        // When its secret is read
        var secret = SyncIpc.FilePathSecret(FilePathRequest("abc123"));

        // Then it is that field's value, not anything in the URL
        Assert.Equal("abc123", secret);
    }

    [Fact]
    public void FilePathSecret_IsEmptyWhenTheFormHasNoSecretField()
    {
        // Given a file-path request with no secret field
        // When its secret is read
        var secret = SyncIpc.FilePathSecret(FilePathRequest(null));

        // Then there is none
        Assert.Null(secret);
    }

    [Theory]
    [InlineData("riftway-ipc://sync/")]
    [InlineData("riftway-ipc://sync/file-path/a-long-secret")]
    [InlineData("riftway-ipc://sync/other-route")]
    [InlineData("not a url")]
    public void IsFilePathRoute_IsFalseForAnyOtherRequest(string url)
    {
        // Given a URL that is not the file-path route
        // When it is checked
        // Then the request is a plain sendSync
        Assert.False(SyncIpc.IsFilePathRoute(url));
    }

    [Fact]
    public void IsFilePathRoute_IsTrueForTheFixedUrl()
    {
        // Given the file-path URL
        // When it is checked
        // Then it is the route
        Assert.True(SyncIpc.IsFilePathRoute(FileUrl));
    }

    [Fact]
    public async Task FilePath_RefusesAnUnregisteredSecretWithoutAPath()
    {
        using var _ = new ShortWait(TimeSpan.FromMilliseconds(50));
        // Given a request whose secret no document registered
        var request = FilePathRequest("guess-unregistered");

        // When it is handled
        var response = await SyncIpc.HandleAsync(request, CancellationToken.None);

        // Then it is refused and no path leaks
        Assert.Equal(403, response.StatusCode);
        Assert.DoesNotContain("/tmp/a.txt", await Read(response));
    }

    [Fact]
    public async Task FilePath_AnswersARegisteredSecretWithThePath()
    {
        // Given a document that registered its secret
        SyncIpc.Register("registered-secret", _page, 1);
        try
        {
            // When its file-path request is handled
            var response = await SyncIpc.HandleAsync(FilePathRequest("registered-secret"), CancellationToken.None);

            // Then it is answered with the uploaded file's path
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("{\"path\":\"/tmp/a.txt\"}", await Read(response));
        }
        finally { SyncIpc.Forget(_page, null); }
    }

    [Fact]
    public async Task FilePath_RefusesARequestWithNoSecret()
    {
        // Given a file-path request without a secret field
        // When it is handled
        var response = await SyncIpc.HandleAsync(FilePathRequest(null), CancellationToken.None);

        // Then it is refused
        Assert.Equal(403, response.StatusCode);
    }

    [Fact]
    public async Task FilePath_RefusesAMethodOtherThanPost()
    {
        // Given a registered secret and a GET to the route
        SyncIpc.Register("get-secret", _page, 1);
        try
        {
            // When it is handled
            var response = await SyncIpc.HandleAsync(FilePathRequest("get-secret", "GET"), CancellationToken.None);

            // Then the method is refused
            Assert.Equal(405, response.StatusCode);
        }
        finally { SyncIpc.Forget(_page, null); }
    }

    [Fact]
    public async Task FilePath_LeavesNoEntryForUnknownSecrets()
    {
        using var _ = new ShortWait(TimeSpan.FromMilliseconds(50));
        // Given the registry's size
        var before = SyncIpc.DocumentCount;

        // When many requests with unknown secrets are handled
        for (var i = 0; i < 20; i++) await SyncIpc.HandleAsync(FilePathRequest("unknown-" + i), CancellationToken.None);

        // Then none was remembered
        Assert.Equal(before, SyncIpc.DocumentCount);
    }

    [Fact]
    public async Task SendSync_ForgetsAnUnregisteredSecretWhenTheWaitIsCancelled()
    {
        // Given a sendSync from a document that has not registered, and a caller that gives up
        var before = SyncIpc.DocumentCount;
        var body = Encoding.UTF8.GetBytes("{\"secret\":\"late-secret\",\"ch\":\"c\",\"args\":[]}");
        var request = new ProtocolRequest("riftway-ipc://sync/", "POST", null, new Dictionary<string, string>(), body, []);
        using var cancel = new CancellationTokenSource();

        // When the wait is cancelled
        var handling = SyncIpc.HandleAsync(request, cancel.Token);
        await cancel.CancelAsync();

        // Then the request ends cancelled and leaves no entry behind
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handling);
        Assert.Equal(before, SyncIpc.DocumentCount);
    }

    [Fact]
    public async Task FilePath_RefusesASecretThatOnlyASendSyncIsWaitingOn()
    {
        using var _ = new ShortWait(TimeSpan.FromMilliseconds(50));
        // Given a sendSync in flight with a made-up secret, which leaves a pending unregistered entry
        var body = Encoding.UTF8.GetBytes("{\"secret\":\"made-up\",\"ch\":\"c\",\"args\":[]}");
        var sync = new ProtocolRequest("riftway-ipc://sync/", "POST", null, new Dictionary<string, string>(), body, []);
        using var cancel = new CancellationTokenSource();
        var waiting = SyncIpc.HandleAsync(sync, cancel.Token);
        try
        {
            // When a file-path request arrives with the same secret
            var response = await SyncIpc.HandleAsync(FilePathRequest("made-up"), CancellationToken.None);

            // Then it is refused and no path leaks
            Assert.Equal(403, response.StatusCode);
            Assert.DoesNotContain("/tmp/a.txt", await Read(response));
        }
        finally
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
    }

    [Fact]
    public void ForgetIfUnregistered_KeepsARegisteredEntry()
    {
        // Given a document that registered its secret
        SyncIpc.Register("kept-secret", _page, 1);
        try
        {
            // When the unregistered-only removal runs for it
            var removed = SyncIpc.ForgetIfUnregistered("kept-secret");

            // Then nothing is removed and the entry stays
            Assert.False(removed);
            Assert.Equal(1, SyncIpc.DocumentCount);
        }
        finally { SyncIpc.Forget(_page, null); }
    }

    [Fact]
    public async Task ForgetIfUnregistered_RemovesAnEntryNoDocumentRegistered()
    {
        // Given a pending entry that a sendSync created for an unregistered secret
        var before = SyncIpc.DocumentCount;
        var body = Encoding.UTF8.GetBytes("{\"secret\":\"never-registered\",\"ch\":\"c\",\"args\":[]}");
        var sync = new ProtocolRequest("riftway-ipc://sync/", "POST", null, new Dictionary<string, string>(), body, []);
        using var cancel = new CancellationTokenSource();
        var waiting = SyncIpc.HandleAsync(sync, cancel.Token);

        // When the unregistered-only removal runs for it
        var removed = SyncIpc.ForgetIfUnregistered("never-registered");

        // Then it is removed
        Assert.True(removed);
        Assert.Equal(before, SyncIpc.DocumentCount);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    // A page needs no CEF here: only its identity is compared.
    private static WebContents NewPage() => (WebContents)RuntimeHelpers.GetUninitializedObject(typeof(WebContents));

    private sealed class ShortWait : IDisposable
    {
        private readonly TimeSpan _wait = SyncIpc.FilePathWait;
        private readonly int _cap = SyncIpc.MaxFilePathWaitersPerPage;

        public ShortWait(TimeSpan wait, int cap = 8)
        {
            SyncIpc.FilePathWait = wait;
            SyncIpc.MaxFilePathWaitersPerPage = cap;
        }

        public void Dispose()
        {
            SyncIpc.FilePathWait = _wait;
            SyncIpc.MaxFilePathWaitersPerPage = _cap;
        }
    }

    [Fact]
    public async Task FilePath_WaitsForASecretRegisteredAfterTheRequestArrived()
    {
        // Given a request whose document has not yet had its sync-hello handled
        using var _ = new ShortWait(TimeSpan.FromSeconds(5));
        var handling = SyncIpc.HandleAsync(FilePathRequest("early-secret"), CancellationToken.None);

        // When the registration lands 100 ms later
        await Task.Delay(100);
        SyncIpc.Register("early-secret", _page, 1);
        try
        {
            // Then the request is answered with the path
            var response = await handling.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("{\"path\":\"/tmp/a.txt\"}", await Read(response));
        }
        finally { SyncIpc.Forget(_page, null); }
    }

    [Fact]
    public async Task FilePath_RefusesAnUnknownSecretAfterTheWaitAndLeavesNoEntry()
    {
        // Given a short wait and the registry's size
        using var _ = new ShortWait(TimeSpan.FromMilliseconds(600));
        var before = SyncIpc.DocumentCount;
        var clock = Stopwatch.StartNew();

        // When a request with a secret nobody registers is handled
        var response = await SyncIpc.HandleAsync(FilePathRequest("never-arrives"), CancellationToken.None);

        // Then it is refused only after the wait, and nothing was remembered
        Assert.Equal(403, response.StatusCode);
        Assert.InRange(clock.ElapsedMilliseconds, 500, 3000);
        Assert.Equal(before, SyncIpc.DocumentCount);
    }

    [Fact]
    public async Task FilePath_RefusesAtOnceWhenThePagesWaiterCapIsReached()
    {
        // Given one page with its cap's worth of unknown-secret requests waiting
        using var _ = new ShortWait(TimeSpan.FromSeconds(30), cap: 8);
        using var cancel = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, 8).Select(i => SyncIpc.HandleAsync(FilePathRequest("spray-" + i), cancel.Token)).ToArray();
        SpinWait.SpinUntil(() => SyncIpc.FilePathWaitersFor(_page) == 8, TimeSpan.FromSeconds(5));
        try
        {
            // When one more unknown secret arrives from that page
            var clock = Stopwatch.StartNew();
            var response = await SyncIpc.HandleAsync(FilePathRequest("spray-over"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

            // Then it is refused without waiting
            Assert.Equal(403, response.StatusCode);
            Assert.True(clock.ElapsedMilliseconds < 1000, $"took {clock.ElapsedMilliseconds} ms");
        }
        finally
        {
            await cancel.CancelAsync();
            foreach (var w in waiting) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => w);
        }
    }

    [Fact]
    public async Task FilePath_APageAtItsCapDoesNotStopAnotherPagesEarlyRequest()
    {
        // Given page A at its waiter cap
        using var _ = new ShortWait(TimeSpan.FromSeconds(30), cap: 8);
        using var cancel = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, 8).Select(i => SyncIpc.HandleAsync(FilePathRequest("flood-" + i), cancel.Token)).ToArray();
        SpinWait.SpinUntil(() => SyncIpc.FilePathWaitersFor(_page) == 8, TimeSpan.FromSeconds(5));
        var other = NewPage();
        try
        {
            // When page B's request arrives before its registration and the registration lands
            var handling = SyncIpc.HandleAsync(FilePathRequest("b-early", page: other), CancellationToken.None);
            await Task.Delay(100);
            SyncIpc.Register("b-early", other, 1);

            // Then B's request waited and was answered
            var response = await handling.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(200, response.StatusCode);
        }
        finally
        {
            SyncIpc.Forget(other, null);
            await cancel.CancelAsync();
            foreach (var w in waiting) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => w);
        }
    }

    [Fact]
    public async Task FilePath_ReleasesAPagesWaiterCountWhenTheWaitTimesOut()
    {
        // Given a request that waits for a secret nobody registers
        using var _ = new ShortWait(TimeSpan.FromMilliseconds(50));

        // When the wait times out
        await SyncIpc.HandleAsync(FilePathRequest("times-out"), CancellationToken.None);

        // Then the page holds no waiter
        Assert.Equal(0, SyncIpc.FilePathWaitersFor(_page));
    }

    [Fact]
    public async Task FilePath_ReleasesAPagesWaiterCountWhenTheWaitIsCancelled()
    {
        // Given a request waiting for a secret nobody registers
        using var _ = new ShortWait(TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource();
        var waiting = SyncIpc.HandleAsync(FilePathRequest("gives-up"), cancel.Token);
        SpinWait.SpinUntil(() => SyncIpc.FilePathWaitersFor(_page) == 1, TimeSpan.FromSeconds(5));

        // When the caller cancels
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        // Then the page holds no waiter
        Assert.Equal(0, SyncIpc.FilePathWaitersFor(_page));
    }

    [Fact]
    public async Task FilePath_AnswersARequestFromThePageThatRegistered()
    {
        // Given a secret registered by one page
        var page = NewPage();
        SyncIpc.Register("bound-secret", page, 1);
        try
        {
            // When that page asks for a path
            var response = await SyncIpc.HandleAsync(FilePathRequest("bound-secret", page: page), CancellationToken.None);

            // Then it is answered
            Assert.Equal(200, response.StatusCode);
        }
        finally { SyncIpc.Forget(page, null); }
    }

    [Fact]
    public async Task FilePath_RefusesARequestFromAnotherPage()
    {
        // Given a secret registered by one page
        var owner = NewPage();
        SyncIpc.Register("stolen-secret", owner, 1);
        try
        {
            // When another page presents it
            var response = await SyncIpc.HandleAsync(FilePathRequest("stolen-secret", page: NewPage()), CancellationToken.None);

            // Then it is refused and no path leaks
            Assert.Equal(403, response.StatusCode);
            Assert.DoesNotContain("/tmp/a.txt", await Read(response));
        }
        finally { SyncIpc.Forget(owner, null); }
    }

    [Fact]
    public async Task FilePath_RefusesARequestWhoseBrowserIsUnknown()
    {
        // Given a secret registered by a page and a request naming no page (service worker, DevTools, a removed browser)
        var owner = NewPage();
        SyncIpc.Register("unknown-page-secret", owner, 1);
        try
        {
            // When it is handled
            var response = await SyncIpc.HandleAsync(FilePathRequest("unknown-page-secret", noPage: true), CancellationToken.None);

            // Then it is refused and no path leaks
            Assert.Equal(403, response.StatusCode);
            Assert.DoesNotContain("/tmp/a.txt", await Read(response));
        }
        finally { SyncIpc.Forget(owner, null); }
    }

    [Fact]
    public async Task Register_AndForgetIfUnregistered_NeverLoseARegisteredSecret()
    {
        // Given two threads lined up on each of many pending secrets: one registers it, the other runs the cancel path
        const int Iterations = 20_000;
        var secrets = Enumerable.Range(0, Iterations).Select(i => "race-" + i).ToArray();
        var gate = new int[Iterations];
        var done = new int[Iterations];
        var lost = 0;

        // When both run at the same moment for every secret
        var registering = Task.Factory.StartNew(() =>
        {
            var spin = new SpinWait();
            for (var i = 0; i < Iterations; i++)
            {
                SyncIpc.Pending(secrets[i]);
                Interlocked.Increment(ref gate[i]);
                spin.Reset();
                while (Volatile.Read(ref gate[i]) < 2) spin.SpinOnce();
                SyncIpc.Register(secrets[i], null!, 1);
                Interlocked.Increment(ref done[i]);
                spin.Reset();
                while (Volatile.Read(ref done[i]) < 2) spin.SpinOnce();
                if (!SyncIpc.IsRegistered(secrets[i])) Interlocked.Increment(ref lost);
            }
        }, TaskCreationOptions.LongRunning);
        var cancelling = Task.Factory.StartNew(() =>
        {
            var spin = new SpinWait();
            for (var i = 0; i < Iterations; i++)
            {
                Interlocked.Increment(ref gate[i]);
                spin.Reset();
                while (Volatile.Read(ref gate[i]) < 2) spin.SpinOnce();
                SyncIpc.ForgetIfUnregistered(secrets[i]);
                Interlocked.Increment(ref done[i]);
            }
        }, TaskCreationOptions.LongRunning);

        // A generous bound so a broken handshake fails with a message instead of hanging the run.
        var both = Task.WhenAll(registering, cancelling);
        if (await Task.WhenAny(both, Task.Delay(TimeSpan.FromMinutes(2))) != both) Assert.Fail("the register/cancel handshake did not finish within 2 minutes");
        await both;
        SyncIpc.Forget(null!, null);

        // Then every secret whose Register returned is still in the registry and registered
        Assert.Equal(0, lost);
    }

    private static async Task<string> Read(ProtocolResponse response)
    {
        using var reader = new StreamReader(response.Body!);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public void FilePathReply_GivesThePathOfTheOneUploadedFile()
    {
        // Given a request whose body held one file element
        // When the reply is built
        var reply = SyncIpc.FilePathReply(["/tmp/a.txt"]);

        // Then it names that path
        Assert.Equal("{\"path\":\"/tmp/a.txt\"}", reply);
    }

    [Fact]
    public void FilePathReply_IsEmptyWhenNoFileBackedTheUpload()
    {
        // Given a request whose File was sent as bytes
        // When the reply is built
        var reply = SyncIpc.FilePathReply([]);

        // Then the path is the empty string
        Assert.Equal("{\"path\":\"\"}", reply);
    }

    [Fact]
    public void FilePathReply_IsEmptyWhenTheBodyHeldSeveralFiles()
    {
        // Given a request that carried more than the one File asked about
        // When the reply is built
        var reply = SyncIpc.FilePathReply(["/tmp/a", "/tmp/b"]);

        // Then no path is guessed
        Assert.Equal("{\"path\":\"\"}", reply);
    }
}
