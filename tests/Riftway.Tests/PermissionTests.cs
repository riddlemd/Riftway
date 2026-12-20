using Riftway.Cef.Interop;

namespace Riftway.Tests;

public sealed class PermissionNamesTests
{
    [Theory]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_AR_SESSION, "ar")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_CAMERA_PAN_TILT_ZOOM, "media")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_CAMERA_STREAM, "media")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_CAPTURED_SURFACE_CONTROL, "captured-surface-control")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_CLIPBOARD, "clipboard-read")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_TOP_LEVEL_STORAGE_ACCESS, "top-level-storage-access")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOCAL_FONTS, "local-fonts")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_GEOLOCATION, "geolocation")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_HAND_TRACKING, "hand-tracking")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_IDLE_DETECTION, "idle-detection")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_MIC_STREAM, "media")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_MIDI_SYSEX, "midiSysex")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_NOTIFICATIONS, "notifications")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_KEYBOARD_LOCK, "keyboardLock")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_POINTER_LOCK, "pointerLock")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_PROTECTED_MEDIA_IDENTIFIER, "mediaKeySystem")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_STORAGE_ACCESS, "storage-access")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_VR_SESSION, "vr")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_WEB_APP_INSTALLATION, "web-app-installation")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_WINDOW_MANAGEMENT, "window-management")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_FILE_SYSTEM_ACCESS, "fileSystem")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOCAL_NETWORK_ACCESS_DEPRECATED, "local-network-access")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOCAL_NETWORK, "local-network")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOOPBACK_NETWORK, "loopback-network")]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_SENSORS, "sensors")]
    public void Of_NamesEachPermissionAsElectron(cef_permission_request_types_t type, string name)
        => Assert.Equal([name], PermissionNames.Of((uint)type));

    [Fact]
    public void Of_CameraAndMicrophoneAreOneMediaRequest()
        => Assert.Equal(["media"], PermissionNames.Of((uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_CAMERA_STREAM | cef_permission_request_types_t.CEF_PERMISSION_TYPE_MIC_STREAM)));

    [Fact]
    public void Of_KeepsEveryDistinctPermission()
        => Assert.Equal(["geolocation", "notifications"], PermissionNames.Of((uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_GEOLOCATION | cef_permission_request_types_t.CEF_PERMISSION_TYPE_NOTIFICATIONS)));

    [Theory]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_DISK_QUOTA)]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_IDENTITY_PROVIDER)]
    [InlineData(cef_permission_request_types_t.CEF_PERMISSION_TYPE_REGISTER_PROTOCOL_HANDLER)]
    public void Of_BitsElectronHasNoNameForAreUnknown(cef_permission_request_types_t type)
        => Assert.Equal(["unknown"], PermissionNames.Of((uint)type));

    [Fact]
    public void Of_UnknownFollowsTheNamedOnes()
        => Assert.Equal(["notifications", "unknown"], PermissionNames.Of((uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_NOTIFICATIONS | cef_permission_request_types_t.CEF_PERMISSION_TYPE_DISK_QUOTA)));

    [Fact]
    public void Of_MultipleDownloadsIsNotAsked()
    {
        Assert.Empty(PermissionNames.Of((uint)cef_permission_request_types_t.CEF_PERMISSION_TYPE_MULTIPLE_DOWNLOADS));
        Assert.Equal(["geolocation"], PermissionNames.Of((uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_MULTIPLE_DOWNLOADS | cef_permission_request_types_t.CEF_PERMISSION_TYPE_GEOLOCATION)));
    }

    [Theory]
    [InlineData(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_AUDIO_CAPTURE, new[] { "audio" })]
    [InlineData(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_VIDEO_CAPTURE, new[] { "video" })]
    [InlineData(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_AUDIO_CAPTURE | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_VIDEO_CAPTURE, new[] { "audio", "video" })]
    [InlineData(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_AUDIO_CAPTURE | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_VIDEO_CAPTURE, new string[0])]
    public void MediaTypesOf_ListsDevicesAudioFirst(cef_media_access_permission_types_t mask, string[] types)
        => Assert.Equal(types, PermissionNames.MediaTypesOf((uint)mask));

    [Fact]
    public void DesktopOf_KeepsOnlyScreenCapture()
    {
        const uint all = (uint)(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_AUDIO_CAPTURE | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_VIDEO_CAPTURE
            | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_AUDIO_CAPTURE | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_VIDEO_CAPTURE);
        Assert.Equal((uint)(cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_AUDIO_CAPTURE | cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_VIDEO_CAPTURE), PermissionNames.DesktopOf(all));
        Assert.Equal(0u, PermissionNames.DesktopOf((uint)cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DEVICE_VIDEO_CAPTURE));
    }

    private const uint DesktopVideo = (uint)cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_VIDEO_CAPTURE;
    private const uint DesktopAudio = (uint)cef_media_access_permission_types_t.CEF_MEDIA_PERMISSION_DESKTOP_AUDIO_CAPTURE;
    private static readonly DisplayMediaSource s_screen = new("screen:0:0", "Entire screen");

    [Fact]
    public void DisplayMediaAllowed_NullRefusesWithoutError()
        => Assert.Equal((0u, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo, null, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_VideoAndLoopbackAudio()
        => Assert.Equal((DesktopVideo | DesktopAudio, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen, Audio = "loopback" }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_LoopbackWithMuteIsSystemAudio()
        => Assert.Equal((DesktopVideo | DesktopAudio, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen, Audio = "loopbackWithMute" }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_AudioLeftOutGivesVideoOnly()
        => Assert.Equal((DesktopVideo, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_AudioNotRequestedIsNotGranted()
        => Assert.Equal((DesktopVideo, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo, new DisplayMediaStreams { Video = s_screen, Audio = "loopback" }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_RequestedVideoMissingIsElectronsError()
        => Assert.Equal((0u, "Video was requested, but no video stream was provided"),
            PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Audio = "loopback" }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_OtherAudioIsElectronsError()
        => Assert.Equal((0u, "audio must be a WebFrameMain, \"loopback\" or \"loopbackWithMute\""),
            PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen, Audio = "speakers" }, loopbackSupported: true));

    [Fact]
    public void DisplayMediaAllowed_LoopbackLeftOutWhereUnsupported()
        => Assert.Equal((DesktopVideo, (string?)null), PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen, Audio = "loopback" }, loopbackSupported: false));

    [Fact]
    public void DisplayMediaAllowed_OtherAudioIsAnErrorEvenWhereLoopbackIsUnsupported()
        => Assert.Equal(0u, PermissionNames.DisplayMediaAllowed(DesktopVideo | DesktopAudio, new DisplayMediaStreams { Video = s_screen, Audio = "speakers" }, loopbackSupported: false).Allowed);

    [Fact]
    public void SettingsOf_NamesWhereChromiumStoresTheAnswer()
    {
        Assert.Equal([cef_content_setting_types_t.CEF_CONTENT_SETTING_TYPE_CLIPBOARD_READ_WRITE, cef_content_setting_types_t.CEF_CONTENT_SETTING_TYPE_GEOLOCATION],
            PermissionNames.SettingsOf((uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_GEOLOCATION | cef_permission_request_types_t.CEF_PERMISSION_TYPE_CLIPBOARD)));
        Assert.Equal([cef_content_setting_types_t.CEF_CONTENT_SETTING_TYPE_NOTIFICATIONS], PermissionNames.SettingsOf((uint)cef_permission_request_types_t.CEF_PERMISSION_TYPE_NOTIFICATIONS));
        Assert.Empty(PermissionNames.SettingsOf((uint)cef_permission_request_types_t.CEF_PERMISSION_TYPE_MULTIPLE_DOWNLOADS));
    }

    [Theory]
    [InlineData("geolocation", false, false, "geolocation", null)]
    [InlineData("notifications", false, false, "notifications", null)]
    [InlineData("push", false, false, "notifications", null)]
    [InlineData("camera", false, false, "media", "video")]
    [InlineData("microphone", false, false, "media", "audio")]
    [InlineData("midi", false, false, "midi", null)]
    [InlineData("midi", true, false, "midiSysex", null)]
    [InlineData("clipboard-read", false, false, "clipboard-read", null)]
    [InlineData("clipboard-write", false, false, "clipboard-sanitized-write", null)]
    [InlineData("clipboard-write", false, true, "clipboard-read", null)]
    [InlineData("gyroscope", false, false, "sensors", null)]
    [InlineData("keyboard-lock", false, false, "keyboardLock", null)]
    [InlineData("pointer-lock", false, false, "pointerLock", null)]
    [InlineData("fullscreen", false, false, "automatic-fullscreen", null)]
    [InlineData("persistent-storage", false, false, "persistent-storage", null)]
    [InlineData("window-management", false, false, "window-management", null)]
    [InlineData("screen-wake-lock", false, false, "screen-wake-lock", null)]
    public void ForQuery_NamesTheCheckAsElectron(string name, bool sysex, bool unsanitized, string permission, string? mediaType)
        => Assert.Equal((permission, mediaType), PermissionNames.ForQuery(new PermissionQuery(name, sysex, unsanitized)));

    [Fact]
    public void ForQuery_AnUnknownNameKeepsChromiumsAnswer() => Assert.Null(PermissionNames.ForQuery(new PermissionQuery("teleportation")));

    [Theory]
    [InlineData("https://riftway.test", "https://riftway.test/")]
    [InlineData("https://riftway.test:8443/", "https://riftway.test:8443/")]
    [InlineData("null", "null")]
    [InlineData("", "")]
    public void OriginUrl_IsTheOriginsUrl(string origin, string url) => Assert.Equal(url, PermissionNames.OriginUrl(origin));
}

public sealed class LocalNetworkAccessTests
{
    [Theory]
    [InlineData("local-network-access")]
    [InlineData("local-network")]
    [InlineData("loopback-network")]
    public void Given_ALocalNetworkAccessPermission_When_APromptAsksForIt_Then_TheCheckHandlerDecidesAsElectron(string name)
    {
        // Given
        // (the permission name is the theory's input)

        // When
        var byCheck = PermissionNames.IsDecidedByCheck(name);

        // Then
        Assert.True(byCheck);
    }

    [Theory]
    [InlineData("media")]
    [InlineData("geolocation")]
    [InlineData("local-fonts")]
    [InlineData("notifications")]
    [InlineData("unknown")]
    public void Given_AnyOtherPermission_When_APromptAsksForIt_Then_TheRequestHandlerDecides(string name)
    {
        // Given
        // (the permission name is the theory's input)

        // When
        var byCheck = PermissionNames.IsDecidedByCheck(name);

        // Then
        Assert.False(byCheck);
    }

    [Fact]
    public void Given_CefsLocalNetworkPromptBits_When_Named_Then_TheyAreTheGrantedOverridesNames()
    {
        // Given
        const uint bits = (uint)(cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOCAL_NETWORK_ACCESS_DEPRECATED
            | cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOCAL_NETWORK | cef_permission_request_types_t.CEF_PERMISSION_TYPE_LOOPBACK_NETWORK);

        // When
        var names = PermissionNames.Of(bits);

        // Then
        Assert.Equal(PermissionNames.LocalNetwork, names);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void Given_ASessionAndItsCheckHandler_When_ItsPagesStart_Then_OnlyTheDefaultSessionWithoutOneGrantsLocalNetworkUnasked(
        bool defaultSession, bool hasCheckHandler, bool granted)
    {
        // Given
        var session = (Default: defaultSession, CheckHandler: hasCheckHandler);

        // When
        var unasked = PermissionNames.GrantsLocalNetworkUnasked(session.Default, session.CheckHandler);

        // Then
        Assert.Equal(granted, unasked);
    }
}

public sealed class LocalNetworkGrantStateTests
{
    [Fact]
    public void Given_AGrantWaitingForItsContextId_When_AHandlerIsSetBeforeTheIdArrives_Then_NoGrantIsSent()
    {
        // Given
        var state = new LocalNetworkGrantState();
        Assert.Equal(LocalNetworkGrantAction.Grant, state.PageStarted(grantsUnasked: true));

        // When
        var reset = state.Sync(grantsUnasked: false, hasPages: true);
        var sent = LocalNetworkGrantState.Steps(grantsUnasked: false, hasBrowser: true).Contains(PermissionStep.RiftwayGrant);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Reset, reset);
        Assert.False(sent);
    }

    [Fact]
    public void Given_AGrantWaitingForItsContextId_When_ThePageClosesBeforeTheIdArrives_Then_NoGrantIsSent()
    {
        // Given
        const bool hasBrowser = false;

        // When
        var sent = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser).Contains(PermissionStep.RiftwayGrant);

        // Then
        Assert.False(sent);
    }

    [Fact]
    public void Given_AGrantWaitingForItsContextId_When_NothingChangedBeforeTheIdArrives_Then_TheGrantIsSent()
    {
        // Given
        const bool hasBrowser = true;

        // When
        var sent = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser).Contains(PermissionStep.RiftwayGrant);

        // Then
        Assert.True(sent);
    }

    [Fact]
    public void Given_AppliedGrant_When_AHandlerIsFirstSet_Then_OneResetGoesOut()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Reset, action);
        Assert.False(state.Applied);
    }

    [Fact]
    public void Given_AHandlerSetAfterAGrant_When_APageCloses_Then_NothingIsSent()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);
        state.Sync(grantsUnasked: false, hasPages: true);

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.None, action);
    }

    [Fact]
    public void Given_AHandlerSetAfterAGrant_When_ItIsReplacedByAnother_Then_NothingIsSent()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);
        state.Sync(grantsUnasked: false, hasPages: true);

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.None, action);
    }

    [Fact]
    public void Given_NoHandler_When_APageCloses_Then_TheRemainingPagesGrantAgainAndTheGrantStaysApplied()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);

        // When
        var action = state.Sync(grantsUnasked: true, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Grant, action);
        Assert.True(state.Applied);
    }

    [Fact]
    public void Given_AHandlerSetAfterAGrant_When_ItIsCleared_Then_ThePagesGrantAgain()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);
        state.Sync(grantsUnasked: false, hasPages: true);

        // When
        var action = state.Sync(grantsUnasked: true, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Grant, action);
        Assert.True(state.Applied);
    }

    [Fact]
    public void Given_AHandlerSetAfterAGrant_When_ItIsClearedAndSetAgain_Then_ASecondResetGoesOut()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);
        state.Sync(grantsUnasked: false, hasPages: true);
        state.Sync(grantsUnasked: true, hasPages: true);

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Reset, action);
    }

    [Fact]
    public void Given_APageStartedWithAHandlerSet_When_AnotherHandlerReplacesIt_Then_NothingIsSent()
    {
        // Given
        var state = new LocalNetworkGrantState();
        Assert.Equal(LocalNetworkGrantAction.None, state.PageStarted(grantsUnasked: false));

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.None, action);
    }
}

public sealed class PermissionSendOrderTests
{
    private static readonly PermissionStep[] GrantThenRecord = [PermissionStep.RiftwayGrant, PermissionStep.AppOverrides];

    [Fact]
    public void Given_NoCheckHandler_When_APageStarts_Then_RiftwaysGrantIsSentBeforeTheAppsRecord()
    {
        // Given
        var state = new LocalNetworkGrantState();

        // When
        var action = state.PageStarted(grantsUnasked: true);
        var steps = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Grant, action);
        Assert.Equal(GrantThenRecord, steps);
    }

    [Fact]
    public void Given_NoCheckHandler_When_APageClosesAndTheGrantIsSentAgain_Then_RiftwaysGrantIsSentBeforeTheAppsRecord()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);

        // When
        var action = state.Sync(grantsUnasked: true, hasPages: true);
        var steps = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Grant, action);
        Assert.Equal(GrantThenRecord, steps);
    }

    [Fact]
    public void Given_AGrantApplied_When_ACheckHandlerIsSet_Then_OnlyTheAppsRecordFollowsTheReset()
    {
        // Given
        var state = new LocalNetworkGrantState();
        state.PageStarted(grantsUnasked: true);

        // When
        var action = state.Sync(grantsUnasked: false, hasPages: true);
        var steps = LocalNetworkGrantState.Steps(grantsUnasked: false, hasBrowser: true);

        // Then
        Assert.Equal(LocalNetworkGrantAction.Reset, action);
        Assert.Equal([PermissionStep.AppOverrides], steps);
    }

    [Fact]
    public void Given_NoCheckHandler_When_TheAppResetsItsOverrides_Then_RiftwaysGrantIsSentBeforeTheEmptiedRecord()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", "{\"permission\":{\"name\":\"notifications\"},\"setting\":\"granted\"}", "ctx");

        // When
        record.Apply("Browser.resetPermissions", null, "ctx");
        var steps = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser: true);

        // Then
        Assert.Equal(GrantThenRecord, steps);
        Assert.Empty(record.Replay());
    }

    [Fact]
    public void Given_ThePageHasNoBrowser_When_TheStepsAreAsked_Then_NothingIsSent()
    {
        // Given
        const bool hasBrowser = false;

        // When
        var steps = LocalNetworkGrantState.Steps(grantsUnasked: true, hasBrowser);

        // Then
        Assert.Empty(steps);
    }
}

public sealed class AppPermissionOverridesLimitTests
{
    private static string Set(string name, string setting)
        => $"{{\"permission\":{{\"name\":\"{name}\"}},\"setting\":\"{setting}\"}}";

    [Fact]
    public void Given_ThreeOverrides_When_TheFirstIsSetAgain_Then_ItMovesToTheEndWithTheLatestSetting()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("a", "granted"), "ctx");
        record.Apply("Browser.setPermission", Set("b", "granted"), "ctx");
        record.Apply("Browser.setPermission", Set("c", "granted"), "ctx");

        // When
        record.Apply("Browser.setPermission", Set("a", "denied"), "ctx");

        // Then
        Assert.Equal([Set("b", "granted"), Set("c", "granted"), Set("a", "denied")], record.Replay().Select(c => c.ParamsJson));
    }

    [Fact]
    public void Given_ARecordAtItsCap_When_AnotherPermissionIsSet_Then_TheOldestIsDroppedAndOneWarningIsLogged()
    {
        // Given
        var warnings = new List<string>();
        var record = new AppPermissionOverrides(warnings.Add);
        for (var i = 0; i < AppPermissionOverrides.Capacity; i++) record.Apply("Browser.setPermission", Set($"p{i}", "granted"), "ctx");

        // When
        record.Apply("Browser.setPermission", Set("extra1", "granted"), "ctx");
        record.Apply("Browser.setPermission", Set("extra2", "granted"), "ctx");

        // Then
        var replay = record.Replay();
        Assert.Equal(AppPermissionOverrides.Capacity, replay.Count);
        Assert.Equal(Set("p2", "granted"), replay[0].ParamsJson);
        Assert.Equal(Set("extra2", "granted"), replay[^1].ParamsJson);
        Assert.Single(warnings);
    }

    [Fact]
    public void Given_ARecordAtItsCap_When_AnExistingPermissionIsSetAgain_Then_NothingIsDroppedOrLogged()
    {
        // Given
        var warnings = new List<string>();
        var record = new AppPermissionOverrides(warnings.Add);
        for (var i = 0; i < AppPermissionOverrides.Capacity; i++) record.Apply("Browser.setPermission", Set($"p{i}", "granted"), "ctx");

        // When
        record.Apply("Browser.setPermission", Set("p0", "denied"), "ctx");

        // Then
        Assert.Equal(AppPermissionOverrides.Capacity, record.Replay().Count);
        Assert.Empty(warnings);
    }
}

public sealed class AppPermissionOverridesTests
{
    private const string Own = "ctx-own";

    private static string Set(string name, string setting, string? origin = null, string? context = null)
        => $"{{\"permission\":{{\"name\":\"{name}\"}},\"setting\":\"{setting}\"{(origin is null ? "" : $",\"origin\":\"{origin}\"")}{(context is null ? "" : $",\"browserContextId\":\"{context}\"")}}}";

    [Fact]
    public void Given_NothingRecorded_When_ASetPermissionSucceeds_Then_ItIsReplayed()
    {
        // Given
        var record = new AppPermissionOverrides();

        // When
        record.Apply("Browser.setPermission", Set("notifications", "granted"), Own);

        // Then
        Assert.Equal([("Browser.setPermission", Set("notifications", "granted"))], record.Replay());
    }

    [Fact]
    public void Given_AnOverrideRecorded_When_TheSamePermissionAndOriginIsSetAgain_Then_OnlyTheLaterOneIsReplayed()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted", "https://a.test"), Own);

        // When
        record.Apply("Browser.setPermission", Set("notifications", "denied", "https://a.test"), Own);

        // Then
        Assert.Equal([("Browser.setPermission", Set("notifications", "denied", "https://a.test"))], record.Replay());
    }

    [Fact]
    public void Given_AnOverrideRecorded_When_TheSamePermissionIsSetForAnotherOrigin_Then_BothAreReplayed()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted", "https://a.test"), Own);

        // When
        record.Apply("Browser.setPermission", Set("notifications", "granted", "https://b.test"), Own);

        // Then
        Assert.Equal(2, record.Replay().Count);
    }

    [Fact]
    public void Given_AnOverrideRecorded_When_AnotherPermissionIsSet_Then_BothAreReplayedInTheOrderTheAppSentThem()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted"), Own);
        record.Apply("Browser.setPermission", Set("geolocation", "denied"), Own);

        // When
        record.Apply("Browser.setPermission", Set("notifications", "denied"), Own);

        // Then
        Assert.Equal([Set("geolocation", "denied"), Set("notifications", "denied")], record.Replay().Select(c => c.ParamsJson));
    }

    [Fact]
    public void Given_NothingRecorded_When_GrantPermissionsSucceeds_Then_ItIsReplayedWithItsOrigin()
    {
        // Given
        var record = new AppPermissionOverrides();
        const string Grant = "{\"permissions\":[\"notifications\"],\"origin\":\"https://a.test\"}";

        // When
        record.Apply("Browser.grantPermissions", Grant, Own);

        // Then
        Assert.Equal([("Browser.grantPermissions", Grant)], record.Replay());
    }

    [Fact]
    public void Given_OverridesRecorded_When_TheAppResetsPermissions_Then_NothingIsReplayed()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted"), Own);
        record.Apply("Browser.grantPermissions", "{\"permissions\":[\"geolocation\"]}", Own);

        // When
        record.Apply("Browser.resetPermissions", null, Own);

        // Then
        Assert.Empty(record.Replay());
    }

    [Fact]
    public void Given_AnOverrideRecorded_When_ACommandNamesAnotherContext_Then_ItIsIgnored()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted"), Own);

        // When
        record.Apply("Browser.setPermission", Set("geolocation", "granted", context: "ctx-other"), Own);
        record.Apply("Browser.resetPermissions", "{\"browserContextId\":\"ctx-other\"}", Own);

        // Then
        Assert.Equal([Set("notifications", "granted")], record.Replay().Select(c => c.ParamsJson));
    }

    [Fact]
    public void Given_ACommandNamesThePagesOwnContext_When_ItIsRecorded_Then_ItIsReplayedWithoutTheId()
    {
        // Given
        var record = new AppPermissionOverrides();

        // When
        record.Apply("Browser.setPermission", Set("notifications", "granted", context: Own), Own);

        // Then
        Assert.Equal([Set("notifications", "granted")], record.Replay().Select(c => c.ParamsJson));
    }

    [Fact]
    public void Given_ACommandNamesAContext_When_ThePagesContextIsNotKnown_Then_ItIsIgnored()
    {
        // Given
        var record = new AppPermissionOverrides();

        // When
        record.Apply("Browser.setPermission", Set("notifications", "granted", context: Own), pageContext: null);

        // Then
        Assert.Empty(record.Replay());
    }

    [Fact]
    public void Given_AnOverrideRecorded_When_AnUnrelatedCommandSucceeds_Then_TheRecordIsUnchanged()
    {
        // Given
        var record = new AppPermissionOverrides();
        record.Apply("Browser.setPermission", Set("notifications", "granted"), Own);

        // When
        record.Apply("Browser.getVersion", null, Own);

        // Then
        Assert.Single(record.Replay());
    }
}
