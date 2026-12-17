using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Notulist;

/// <summary>Wat op de Mac anders gaat dan in Windows: bestandskeuze, klembord, het Dock-pictogram.</summary>
public sealed partial class MainWindow
{
    MenuFlyout SeriesMenu => (MenuFlyout)SeriesMenuBtn.Flyout!;
    MenuFlyout OpenMeetingMenu => (MenuFlyout)OpenMeetingBtn.Flyout!;

    async Task<IStorageFolder?> Folder(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return null;
        try { return await StorageProvider.TryGetFolderFromPathAsync(path); }
        catch { return null; }
    }

    /// <summary>Eén bestand kiezen; geeft het pad of null.</summary>
    async Task<string?> PickFile(string title, string typeName, string[] extensions, string? startDir = null)
    {
        var res = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            SuggestedStartLocation = await Folder(startDir ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = extensions.Select(e => "*" + e).ToList() }],
        });
        return res.Count > 0 ? res[0].TryGetLocalPath() : null;
    }

    /// <summary>Een map kiezen; geeft het pad of null.</summary>
    async Task<string?> PickFolder(string title, string? startDir = null)
    {
        var res = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title, AllowMultiple = false, SuggestedStartLocation = await Folder(startDir),
        });
        return res.Count > 0 ? res[0].TryGetLocalPath() : null;
    }

    async Task CopyText(string text)
    {
        if (Clipboard is { } cb) await cb.SetTextAsync(text);
    }

    // ---- Dock-pictogram laten springen (geen geluid: dat zou in de opname komen)
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_getClass")]
    static extern IntPtr ObjcClass(string name);
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName")]
    static extern IntPtr Sel(string name);
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern long SendLong(IntPtr target, IntPtr selector, ulong arg);

    /// <summary>Het Dock-pictogram laten springen tot je naar Notulist kijkt (NSCriticalRequest).</summary>
    void FlashTaskbar()
    {
        if (!OperatingSystem.IsMacOS() || IsActive) return;
        try
        {
            var app = Send(ObjcClass("NSApplication"), Sel("sharedApplication"));
            SendLong(app, Sel("requestUserAttention:"), 0);
        }
        catch (Exception e) { Log.Write("Dock: " + e.Message); }
    }
}
