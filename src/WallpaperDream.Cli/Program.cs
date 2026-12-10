using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WallpaperDream.Cli;

internal static class Program
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static async Task<int> Main(string[] args)
    {
        AttachConsole(AttachParentProcess);

        var argList = args.ToList();
        int? explicitPort = null;
        for (int i = 0; i < argList.Count - 1; i++)
        {
            if (argList[i].Equals("--port", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(argList[i + 1], out int parsedPort))
            {
                explicitPort = parsedPort;
                argList.RemoveRange(i, 2);
                break;
            }
        }

        if (argList.Count == 0 ||
            argList[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        int port = explicitPort ?? ResolveActivePort();
        string baseUrl = $"http://127.0.0.1:{port}";

        try
        {
            string cmd = argList[0].ToLowerInvariant();
            switch (cmd)
            {
                case "status":
                    return await SendAsync(HttpMethod.Get, $"{baseUrl}/api/status");

                case "show":
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/ui/show");

                case "safe":
                case "sfw":
                {
                    if (argList.Count >= 2)
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/safe/{Uri.EscapeDataString(argList[1])}");
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/safe");
                }

                case "picker":
                {
                    string query = argList.Count >= 2 && int.TryParse(argList[1], out int s)
                        ? $"?screen={s}"
                        : string.Empty;
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/ui/picker{query}");
                }

                case "random":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl random all | wallctl random <screen> [folder]");
                        return 2;
                    }

                    if (argList[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/random/all");
                    }

                    string screen = argList[1];
                    string query = argList.Count >= 3
                        ? $"?folder={Uri.EscapeDataString(argList[2])}"
                        : string.Empty;
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/random/{Uri.EscapeDataString(screen)}{query}");
                }

                case "prev":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl prev <screen>");
                        return 2;
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/prev/{Uri.EscapeDataString(argList[1])}");
                }

                case "cursor":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl cursor next | prev | screen <screen>");
                        return 2;
                    }

                    if (argList[1].Equals("next", StringComparison.OrdinalIgnoreCase))
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/next");
                    }

                    if (argList[1].Equals("prev", StringComparison.OrdinalIgnoreCase))
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/prev");
                    }

                    if (argList[1].Equals("screen", StringComparison.OrdinalIgnoreCase) && argList.Count >= 3)
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/screen/{Uri.EscapeDataString(argList[2])}");
                    }

                    Console.Error.WriteLine("Usage : wallctl cursor next | prev | screen <screen>");
                    return 2;
                }

                case "timer":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl timer pause|resume|toggle");
                        return 2;
                    }

                    string sub = argList[1].ToLowerInvariant();
                    if (sub is not ("pause" or "resume" or "toggle"))
                    {
                        Console.Error.WriteLine("Usage : wallctl timer pause|resume|toggle");
                        return 2;
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/timer/{sub}");
                }

                default:
                    Console.Error.WriteLine($"Commande inconnue : {argList[0]}");
                    PrintUsage();
                    return 2;
            }
        }
        catch (HttpRequestException ex)
        {
            Console.Error.WriteLine($"Impossible de joindre Wallpaper Dream sur {baseUrl} ({ex.Message}).");
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Erreur : {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> SendAsync(HttpMethod method, string url)
    {
        using var req = new HttpRequestMessage(method, url);
        if (method == HttpMethod.Post)
        {
            req.Content = new StringContent(string.Empty);
        }

        using var resp = await Http.SendAsync(req);
        string body = await resp.Content.ReadAsStringAsync();
        if (!string.IsNullOrWhiteSpace(body))
        {
            Console.WriteLine(body);
        }
        return resp.IsSuccessStatusCode ? 0 : 1;
    }

    private static int ResolveActivePort()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "runtime.json"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperDream",
                "runtime.json")
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (!File.Exists(path)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("apiPort", out var portElem) &&
                    portElem.TryGetInt32(out int port) &&
                    port is >= 1024 and <= 65535)
                {
                    return port;
                }
            }
            catch
            {
            }
        }

        return 8771;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            wallctl — Contrôle CLI silencieux pour Wallpaper Dream (Stream Deck)

            Commandes :
              wallctl status
              wallctl show
              wallctl picker [screen]
              wallctl random all
              wallctl safe [screen]
              wallctl random <screen> [A|B|nom_dossier|index]
              wallctl prev <screen>
              wallctl cursor next
              wallctl cursor prev
              wallctl cursor screen <screen>
              wallctl timer pause | resume | toggle

            Options :
              --port <n>    Forcer le port API (sinon lecture automatique de runtime.json / 8771)
            """);
    }
}
