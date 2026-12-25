using System.Runtime.Versioning;
using Microsoft.Win32;
using pxdStandard;

namespace pxdMediaManager.Services;

/// <summary>
/// magnet: links. Windows opens them with this app (registered per user, only when no other program has claimed
/// them); the app sends each one through the usual category prompt and drops it into the chosen category's folder as
/// a .magnet file. qBittorrent monitors each category folder and downloads into it.
/// </summary>
public sealed record MagnetLink(string Uri, string? Hash, string? DisplayName, long? Size)
{
    /// <summary>A name for the prompt and the .magnet file: the dn= name, else the info hash.</summary>
    public string Name => DisplayName ?? Hash ?? "magnet link";

    public static bool Looks(string? text) =>
        text is not null && text.TrimStart().StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a magnet URI; null when it isn't one or has no BitTorrent info hash.</summary>
    public static MagnetLink? Parse(string? text)
    {
        if (!Looks(text))
            return null;

        var uri = text!.Trim();
        string? hash = null, name = null;
        long? size = null;
        foreach (var part in uri[(uri.IndexOf('?') + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = part[..eq].ToLowerInvariant();
            string value;
            try
            {
                value = System.Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            }
            catch
            {
                continue;
            }

            switch (key)
            {
                case "xt" when value.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase):
                case "xt" when value.StartsWith("urn:btmh:", StringComparison.OrdinalIgnoreCase):
                    hash ??= value[9..];
                    break;
                case "dn" when !string.IsNullOrWhiteSpace(value):
                    name ??= value.Trim();
                    break;
                case "xl" when long.TryParse(value, out var bytes) && bytes > 0:
                    size ??= bytes;
                    break;
            }
        }

        return hash is { Length: > 0 } ? new MagnetLink(uri, hash, name, size) : null;
    }

    private const string ClassKey = @"Software\Classes\magnet";

    /// <summary>
    /// Makes Windows open magnet: links with this exe. Leaves another program's registration alone; refreshes our own
    /// (the exe may have moved). Returns what happened, for the activity log.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static string? RegisterHandler(string exePath)
    {
        if (pxdStore.IsPackaged)
            return null; // the Store package offers itself for magnet links (packaging\AppxManifest.xml)
        try
        {
            var command = $"\"{exePath}\" \"%1\"";
            // HKEY_CLASSES_ROOT shows the per-user registration, else the all-users one.
            using (var existing = Registry.ClassesRoot.OpenSubKey(@"magnet\shell\open\command"))
            {
                var current = existing?.GetValue(null) as string;
                if (current == command)
                    return null;
                if (!string.IsNullOrWhiteSpace(current) && !current.Contains(Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase))
                    return null; // another torrent program owns magnet links on this PC
            }

            using var key = Registry.CurrentUser.CreateSubKey(ClassKey);
            key.SetValue(null, "URL:Magnet link");
            key.SetValue("URL Protocol", "");
            using (var icon = key.CreateSubKey("DefaultIcon"))
                icon.SetValue(null, $"\"{exePath}\",0");
            using (var cmd = key.CreateSubKey(@"shell\open\command"))
                cmd.SetValue(null, command);
            return "Magnet links now open in pxd Media Manager";
        }
        catch
        {
            return null; // best effort; magnets just won't be caught
        }
    }
}
