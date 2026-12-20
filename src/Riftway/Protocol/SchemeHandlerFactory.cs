using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Riftway.Cef;
using Riftway.Cef.Interop;

namespace Riftway;

/// <summary><c>cef_scheme_handler_factory_t</c>: one <see cref="ResourceHandler"/> per request.</summary>
internal sealed unsafe class SchemeHandlerFactory
{
    private readonly Func<ProtocolRequest, CancellationToken, Task<ProtocolResponse>> _handler;
    private readonly Func<string, bool>? _accepts;

    /// <param name="handler">Answers each request.</param>
    /// <param name="accepts">Asked first, on CEF's IO thread, with the URL: false leaves the request to CEF's own
    /// handling (for <c>file://</c>, Chromium's file loader). Null takes every request.</param>
    public SchemeHandlerFactory(Func<ProtocolRequest, CancellationToken, Task<ProtocolResponse>> handler, Func<string, bool>? accepts = null)
    {
        _handler = handler;
        _accepts = accepts;
        Native = NativeObject.Create<cef_scheme_handler_factory_t>(this);
        Native->create = &Create;
    }

    public cef_scheme_handler_factory_t* Native { get; }

    // The factory's request is read-only and carries nothing of the cef_urlrequest_t that sent it, so a request that
    // skips handlers is tagged by a one-off fragment, which never goes on the wire.
    private static readonly ConcurrentDictionary<string, byte> s_bypassMarks = new(StringComparer.Ordinal);

    /// <summary>A fragment that makes every factory decline the request, until <see cref="ReleaseBypassMark"/>.</summary>
    internal static string NewBypassMark()
    {
        var mark = "riftway-bypass-" + Guid.NewGuid().ToString("N");
        s_bypassMarks[mark] = 0;
        return mark;
    }

    internal static void ReleaseBypassMark(string mark) => s_bypassMarks.TryRemove(mark, out _);

    /// <summary><paramref name="url"/> with its fragment replaced by <paramref name="mark"/>.</summary>
    internal static string WithBypassMark(string url, string mark)
    {
        var hash = url.IndexOf('#');
        return (hash < 0 ? url : url[..hash]) + "#" + mark;
    }

    internal static bool IsBypassed(string url)
    {
        var hash = url.IndexOf('#');
        return hash >= 0 && s_bypassMarks.ContainsKey(url[(hash + 1)..]);
    }

    // Runs on CEF's IO thread, which all networking shares: snapshot and return, never wait.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static cef_resource_handler_t* Create(
        cef_scheme_handler_factory_t* self, cef_browser_t* browser, cef_frame_t* frame,
        cef_string_utf16_t* schemeName, cef_request_t* request)
    {
        try
        {
            // Null is CEF's default handling: the network for http(s), net::ERR_UNKNOWN_URL_SCHEME otherwise.
            var url = CefString.ReadUserFree(request->get_url(request));
            if (IsBypassed(url)) return null;
            var owner = NativeObject.Owner<SchemeHandlerFactory>(self);
            if (owner._accepts is not null && !owner._accepts(url)) return null;
            // CEF's browser is only borrowed here; its id names the page without keeping the native object.
            var page = browser is null ? null : WebContents.FromBrowserId(browser->get_identifier(browser));
            return new ResourceHandler(Snapshot(request, page), owner._handler).Native;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Riftway] Protocol request could not be read: {e}");
            return null;
        }
        finally
        {
            NativeObject.Release(browser);
            NativeObject.Release(frame);
            NativeObject.Release(request);
        }
    }

    private static ProtocolRequest Snapshot(cef_request_t* request, WebContents? page)
    {
        var url = CefString.ReadUserFree(request->get_url(request));
        var method = CefString.ReadUserFree(request->get_method(request));
        var referrer = CefString.ReadUserFree(request->get_referrer_url(request));

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var map = CefNative.cef_string_multimap_alloc();
        request->get_header_map(request, map);
        var count = CefNative.cef_string_multimap_size(map);
        for (nuint i = 0; i < count; i++)
        {
            cef_string_utf16_t key = default;
            cef_string_utf16_t value = default;
            if (CefNative.cef_string_multimap_key(map, i, &key) == 0 || CefNative.cef_string_multimap_value(map, i, &value) == 0)
            {
                CefString.Clear(&key);
                continue;
            }

            var name = CefString.Read(&key);
            var text = CefString.Read(&value);
            headers[name] = headers.TryGetValue(name, out var existing) ? $"{existing}, {text}" : text;
            CefString.Clear(&key);
            CefString.Clear(&value);
        }
        CefNative.cef_string_multimap_free(map);

        byte[]? body = null;
        var files = new List<string>();
        var postData = request->get_post_data(request);
        if (postData is not null)
        {
            var elementCount = postData->get_element_count(postData);
            var elements = new cef_post_data_element_t*[(int)elementCount];
            using var buffer = new MemoryStream();
            fixed (cef_post_data_element_t** first = elements)
            {
                postData->get_elements(postData, &elementCount, first);
            }

            foreach (var element in elements)
            {
                if (element is null) continue;
                switch (element->get_type(element))
                {
                    case cef_postdataelement_type_t.PDE_TYPE_BYTES:
                        var size = element->get_bytes_count(element);
                        var bytes = new byte[(int)size];
                        fixed (byte* data = bytes) element->get_bytes(element, size, data);
                        buffer.Write(bytes);
                        break;
                    case cef_postdataelement_type_t.PDE_TYPE_FILE:
                        files.Add(CefString.ReadUserFree(element->get_file(element)));
                        break;
                }
                NativeObject.Release(element);
            }

            body = buffer.ToArray();
            NativeObject.Release(postData);
        }

        return new ProtocolRequest(url, method, referrer.Length == 0 ? null : referrer, headers, body, files) { Page = page };
    }
}
