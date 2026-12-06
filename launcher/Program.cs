using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Meatcord;

/// <summary>
/// Serves meatcord.html over loopback and opens it in a chromeless browser window.
///
/// Why a server at all: browsers refuse camera access on file:// URLs, so the app
/// cannot simply be double-clicked. This is the smallest thing that makes it feel
/// like an app anyway — one binary, no install, no console, no terminal left open.
///
/// Deliberately a raw TcpListener rather than HttpListener: HttpListener needs a
/// URL ACL reservation (an admin step) even for loopback, which would make a
/// double-click app prompt for elevation.
/// </summary>
internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static void Fatal(string message)
    {
        MessageBoxW(IntPtr.Zero, message, "Meatcord", 0x10 /* MB_ICONERROR */);
        Environment.Exit(1);
    }

    private static string _root = "";

    private static int Main()
    {
        try { return Run(); }
        catch (Exception ex) { Fatal("Meatcord failed to start.\n\n" + ex.Message); return 1; }
    }

    private static int Run()
    {
        _root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var page = Path.Combine(_root, "meatcord.html");
        if (!File.Exists(page))
        {
            Fatal("meatcord.html wasn't found next to Meatcord.exe.\n\n" +
                  "Keep the two files in the same folder.\n\nLooked in:\n" + _root);
            return 1;
        }

        // A FIXED port, because the browser scopes storage per origin: saved
        // settings, the drafts database, the linked project folder and the camera
        // permission all belong to http://127.0.0.1:<port>. An ephemeral port gave
        // every launch a different origin, so the app opened brand new and empty
        // each time. The number is high and obscure enough not to collide with the
        // usual dev servers; if something does hold it, fall back to an ephemeral
        // one, since a working app that forgets beats one that will not start.
        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, 47823);
            listener.Start();
        }
        catch (SocketException)
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
        }
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var cts = new CancellationTokenSource();
        _ = Task.Run(() => ServeLoop(listener, cts.Token));

        var url = $"http://127.0.0.1:{port}/meatcord.html";
        var browser = FindBrowser();
        if (browser is null)
        {
            Fatal("No Chrome, Edge or Brave installation was found.\n\n" +
                  "Meatcord needs a Chromium browser for its camera and encoder APIs.\n\n" +
                  "You can still open this address manually:\n" + url);
            return 1;
        }

        // A private profile beside the app: camera permission is granted once and
        // remembered, the app can't disturb the user's normal browsing, and it is
        // unaffected by whatever flags or settings their day-to-day browser carries.
        var profile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Meatcord", "browser");
        Directory.CreateDirectory(profile);

        var args = string.Join(' ',
            $"--app={url}",
            $"--user-data-dir=\"{profile}\"",
            "--window-size=1400,900",
            "--no-first-run",
            "--no-default-browser-check",
            "--disable-features=Translate,MediaRouter");

        Process? proc;
        try
        {
            proc = Process.Start(new ProcessStartInfo(browser, args) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Fatal("Couldn't launch the browser.\n\n" + ex.Message);
            return 1;
        }

        // Stay alive only as long as the window is open, then take the server with us.
        proc?.WaitForExit();
        cts.Cancel();
        try { listener.Stop(); } catch { }
        return 0;
    }

    private static string? FindBrowser()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Chrome first, then Edge, then Brave. Not preference so much as risk: Brave
        // hides the folder picker behind a flag, which would silently disable the
        // project-folder and export-to-folder features.
        string[] candidates =
        {
            Path.Combine(pf,    @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(pf86,  @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(local, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(pf86,  @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(pf,    @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(pf,    @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            Path.Combine(pf86,  @"BraveSoftware\Brave-Browser\Application\brave.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task ServeLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { return; }
            _ = Task.Run(() => Handle(client), ct);
        }
    }

    private static async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                var head = await ReadRequestLine(stream);
                if (head is null) return;

                var parts = head.Split(' ');
                if (parts.Length < 2) { await Send(stream, 400, "text/plain", Encoding.UTF8.GetBytes("bad request")); return; }

                var path = Uri.UnescapeDataString(parts[1].Split('?')[0]);
                if (path == "/") path = "/meatcord.html";

                // Confine every request to the app's own folder. Without this a
                // crafted path could walk out of it and serve anything on the disk.
                var full = Path.GetFullPath(Path.Combine(_root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    !full.Equals(_root, StringComparison.OrdinalIgnoreCase))
                {
                    await Send(stream, 403, "text/plain", Encoding.UTF8.GetBytes("forbidden"));
                    return;
                }
                if (!File.Exists(full))
                {
                    await Send(stream, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
                    return;
                }

                var body = await File.ReadAllBytesAsync(full);
                await Send(stream, 200, MimeFor(full), body);
            }
            catch { /* a dropped connection is not worth reporting */ }
        }
    }

    private static async Task<string?> ReadRequestLine(NetworkStream stream)
    {
        var buf = new byte[8192];
        int n = await stream.ReadAsync(buf);
        if (n <= 0) return null;
        var text = Encoding.ASCII.GetString(buf, 0, n);
        var end = text.IndexOf("\r\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    private static async Task Send(NetworkStream stream, int status, string mime, byte[] body)
    {
        var reason = status switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", _ => "Bad Request" };
        // No-cache throughout: editing meatcord.html and relaunching must show the
        // new file, never a copy the browser decided to keep.
        var header =
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {mime}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store, no-cache, must-revalidate, max-age=0\r\n" +
            "Pragma: no-cache\r\n" +
            "Connection: close\r\n\r\n";
        var head = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(head);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".svg" => "image/svg+xml",
        ".ico" => "image/x-icon",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };
}
