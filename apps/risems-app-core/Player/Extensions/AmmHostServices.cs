using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Rise.App.Player.Services;
using Windows.Storage.Pickers;

namespace Rise.App.Player.Extensions;

// The host.* requests the Advanced Metadata Manager calls. Payload and result shapes match the AMM JSON DTOs.
internal static class AmmHostServices
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> ConvertCancels = new(StringComparer.OrdinalIgnoreCase);

    // Registers the requests once at startup. saveMediaTags is the player's own save path, which stops and reopens playback.
    internal static void Register(Func<JsonElement?, Task<JsonElement?>> saveMediaTags)
    {
        var services = ExtensionHost.Services;

        services["host.pickArtwork"] = async _ =>
        {
            var picker = WindowPickers.FileOpen(App.CurrentWindowHandle, PickerLocationId.PicturesLibrary);
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" }) picker.FileTypeFilter.Add(extension);
            var picked = await picker.PickSingleFileAsync();
            if (picked == null) return null;
            return Json(Convert.ToBase64String(await File.ReadAllBytesAsync(picked.Path)));
        };

        services["host.exportArtwork"] = async payload =>
        {
            var artwork = Convert.FromBase64String(Str(payload, "artwork"));
            var picker = WindowPickers.FileSave(App.CurrentWindowHandle, PickerLocationId.PicturesLibrary, Str(payload, "suggestedName"));
            picker.FileTypeChoices.Add(Strings.Get("Picker_Png.Text"), new[] { ".png" });
            picker.FileTypeChoices.Add(Strings.Get("Picker_Jpeg.Text"), new[] { ".jpg" });
            var target = await picker.PickSaveFileAsync();
            if (target != null) await File.WriteAllBytesAsync(target.Path, artwork);
            return null;
        };

        services["host.pickSaveDestination"] = async payload =>
        {
            var picker = WindowPickers.FileSave(App.CurrentWindowHandle, PickerLocationId.VideosLibrary, Str(payload, "suggestedName"));
            picker.FileTypeChoices.Add(Str(payload, "fileTypeLabel"), new[] { Str(payload, "extension") });
            var target = await picker.PickSaveFileAsync();
            return target == null ? null : Json(target.Path);
        };

        services["host.pickLrcLyrics"] = async _ =>
        {
            var picker = WindowPickers.FileOpen(App.CurrentWindowHandle, PickerLocationId.DocumentsLibrary);
            picker.FileTypeFilter.Add(".lrc");
            var picked = await picker.PickSingleFileAsync();
            return picked == null ? null : Json(await File.ReadAllTextAsync(picked.Path));
        };

        services["host.defaultAppName"] = payload =>
            Task.FromResult<JsonElement?>(Json(Shell().GetDefaultAppName(Str(payload, "extensionOrPath"))));

        services["host.openFileLocation"] = payload => Run(() => Shell().OpenFileLocation(Str(payload, "path")));
        services["host.openFile"] = payload => Run(() => Shell().OpenFile(Str(payload, "path")));
        services["host.openWindowsProperties"] = payload => Run(() => Shell().OpenWindowsProperties(Str(payload, "path")));
        services["host.openWithDialog"] = payload => Run(() => Shell().OpenWithDialog(Str(payload, "path")));

        services["host.convert"] = ConvertAsync;
        services["host.convertCancel"] = payload =>
        {
            if (ConvertCancels.TryGetValue(Str(payload, "sourcePath"), out var cts)) cts.Cancel();
            return Task.FromResult<JsonElement?>(null);
        };

        services["host.saveMediaTags"] = saveMediaTags;
    }

    private static WindowsMediaPropertyStorage Shell() => new(App.CurrentWindowHandle);

    // Runs the conversion in the player's libmpv converter. Progress is raised to the AMM as "amm.convertProgress".
    private static async Task<JsonElement?> ConvertAsync(JsonElement? payload)
    {
        var sourcePath = Str(payload, "sourcePath");
        var profile = Get(payload, "profile");
        var request = new MpvConvertRequest(
            sourcePath,
            Str(payload, "destinationPath"),
            new MpvConvertProfile(
                Str(profile, "containerFormat"),
                Str(profile, "videoCodec"),
                Str(profile, "audioCodec"),
                Bool(profile, "isVideoOutput"),
                Bool(profile, "isLossless")),
            Int(payload, "qualityPercent"),
            Bool(payload, "deinterlace"));

        using var cts = new CancellationTokenSource();
        ConvertCancels[sourcePath] = cts;
        try
        {
            var progress = new Progress<double>(percent => PublishProgress(sourcePath, percent));
            await new MpvMediaConverter().ConvertAsync(request, progress, cts.Token);
            return Json(true);
        }
        catch (OperationCanceledException)
        {
            return Json(false);
        }
        finally
        {
            ConvertCancels.TryRemove(sourcePath, out _);
        }
    }

    private static void PublishProgress(string sourcePath, double percent) =>
        AmmExtensionHost.Loaded?.Host.Publish("amm.convertProgress", Json(new { sourcePath, percent }));

    private static Task<JsonElement?> Run(Action action)
    {
        action();
        return Task.FromResult<JsonElement?>(null);
    }

    private static string Str(JsonElement? payload, params string[] path) =>
        Get(payload, path) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement? payload, params string[] path) =>
        Get(payload, path) is { ValueKind: JsonValueKind.True };

    private static int Int(JsonElement? payload, params string[] path) =>
        Get(payload, path) is { } v && v.TryGetInt32(out var i) ? i : 0;

    private static JsonElement? Get(JsonElement? payload, params string[] path)
    {
        var current = payload;
        foreach (var name in path)
        {
            if (current is not { ValueKind: JsonValueKind.Object } obj || !obj.TryGetProperty(name, out var next)) return null;
            current = next;
        }
        return current;
    }

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, Options);
}
