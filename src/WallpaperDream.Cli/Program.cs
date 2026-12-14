using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace WallpaperDream.Cli;

internal static class Program
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const string TokenHeaderName = "X-WallpaperDream-Token";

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
        string? explicitToken = null;
        string? customDataDir = null;
        for (int i = 0; i < argList.Count - 1;)
        {
            if (argList[i].Equals("--port", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(argList[i + 1], out int parsedPort))
            {
                explicitPort = parsedPort;
                argList.RemoveRange(i, 2);
                continue;
            }

            if (argList[i].Equals("--token", StringComparison.OrdinalIgnoreCase))
            {
                explicitToken = argList[i + 1];
                argList.RemoveRange(i, 2);
                continue;
            }

            if (argList[i].Equals("--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                customDataDir = argList[i + 1];
                argList.RemoveRange(i, 2);
                continue;
            }

            i++;
        }

        if (argList.Count == 0 ||
            argList[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var (resolvedPort, resolvedToken) = ResolveActiveRuntime(customDataDir);
        int port = explicitPort ?? resolvedPort;
        string? token = !string.IsNullOrWhiteSpace(explicitToken) ? explicitToken : resolvedToken;
        string baseUrl = $"http://127.0.0.1:{port}";

        try
        {
            string cmd = argList[0].ToLowerInvariant();
            switch (cmd)
            {
                case "status":
                    return await SendAsync(HttpMethod.Get, $"{baseUrl}/api/status", token);

                case "show":
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/ui/show", token);

                case "identify":
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/ui/identify", token);

                case "safe":
                case "sfw":
                {
                    if (argList.Count >= 2)
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/safe/{Uri.EscapeDataString(argList[1])}", token);
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/safe", token);
                }

                case "picker":
                {
                    string query = argList.Count >= 2 && int.TryParse(argList[1], out int s)
                        ? $"?screen={s}"
                        : string.Empty;
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/ui/picker{query}", token);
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
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/random/all", token);
                    }

                    string screen = argList[1];
                    string query = argList.Count >= 3
                        ? $"?folder={Uri.EscapeDataString(argList[2])}"
                        : string.Empty;
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/random/{Uri.EscapeDataString(screen)}{query}", token);
                }

                case "prev":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl prev <screen>");
                        return 2;
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/prev/{Uri.EscapeDataString(argList[1])}", token);
                }

                case "next":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl next <screen>");
                        return 2;
                    }
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/next/{Uri.EscapeDataString(argList[1])}", token);
                }

                case "lock":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl lock <screen> [on|off]");
                        return 2;
                    }

                    string query = string.Empty;
                    if (argList.Count >= 3)
                    {
                        string val = argList[2].Trim().ToLowerInvariant();
                        if (val is "on" or "true" or "1")
                        {
                            query = "?locked=true";
                        }
                        else if (val is "off" or "false" or "0")
                        {
                            query = "?locked=false";
                        }
                        else
                        {
                            Console.Error.WriteLine("Usage : wallctl lock <screen> [on|off]");
                            return 2;
                        }
                    }

                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/wallpaper/lock/{Uri.EscapeDataString(argList[1])}{query}", token);
                }

                case "apply-all":
                case "span":
                {
                    if (argList.Count < 2 || string.IsNullOrWhiteSpace(argList[1]))
                    {
                        Console.Error.WriteLine($"Usage : wallctl {cmd} <path>");
                        return 2;
                    }

                    string fullPath = Path.GetFullPath(argList[1]);
                    string route = cmd == "span" ? "/api/wallpaper/span" : "/api/wallpaper/apply-all";
                    string jsonBody = JsonSerializer.Serialize(new { path = fullPath });
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}{route}", token, jsonBody);
                }

                case "scene":
                {
                    if (argList.Count < 2)
                    {
                        Console.Error.WriteLine("Usage : wallctl scene list | apply <name|id> | save <name>");
                        return 2;
                    }

                    string sub = argList[1].ToLowerInvariant();
                    if (sub == "list")
                    {
                        return await SendAsync(HttpMethod.Get, $"{baseUrl}/api/scenes", token);
                    }

                    if (sub == "apply" && argList.Count >= 3)
                    {
                        string nameOrId = string.Join(" ", argList.Skip(2));
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/scenes/apply/{Uri.EscapeDataString(nameOrId)}", token);
                    }

                    if (sub == "save" && argList.Count >= 3)
                    {
                        string name = string.Join(" ", argList.Skip(2));
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/scenes/save?name={Uri.EscapeDataString(name)}", token);
                    }

                    Console.Error.WriteLine("Usage : wallctl scene list | apply <name|id> | save <name>");
                    return 2;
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
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/next", token);
                    }

                    if (argList[1].Equals("prev", StringComparison.OrdinalIgnoreCase))
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/prev", token);
                    }

                    if (argList[1].Equals("screen", StringComparison.OrdinalIgnoreCase) && argList.Count >= 3)
                    {
                        return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/cursor/screen/{Uri.EscapeDataString(argList[2])}", token);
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
                    return await SendAsync(HttpMethod.Post, $"{baseUrl}/api/timer/{sub}", token);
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

    private static async Task<int> SendAsync(HttpMethod method, string url, string? token, string? jsonBody = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.TryAddWithoutValidation(TokenHeaderName, token);
        }

        if (method == HttpMethod.Post)
        {
            req.Content = jsonBody is not null
                ? new StringContent(jsonBody, Encoding.UTF8, "application/json")
                : new StringContent(string.Empty);
        }

        using var resp = await Http.SendAsync(req);
        string body = await resp.Content.ReadAsStringAsync();
        if (!string.IsNullOrWhiteSpace(body))
        {
            Console.WriteLine(body);
        }
        return resp.IsSuccessStatusCode ? 0 : 1;
    }

    private static (int Port, string? Token) ResolveActiveRuntime(string? customDataDir)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(customDataDir))
        {
            candidates.Add(Path.Combine(customDataDir, "runtime.json"));
        }
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "runtime.json"));
        candidates.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WallpaperDream",
            "runtime.json"));

        foreach (string path in candidates)
        {
            try
            {
                if (!File.Exists(path)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;

                if (root.TryGetProperty("processId", out var pidElem) &&
                    pidElem.TryGetInt32(out int pid))
                {
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        if (proc.HasExited) continue;
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                }

                if (root.TryGetProperty("apiPort", out var portElem) &&
                    portElem.TryGetInt32(out int port) &&
                    port is >= 1024 and <= 65535)
                {
                    string? token = root.TryGetProperty("apiToken", out var tokenElem) &&
                                    tokenElem.ValueKind == JsonValueKind.String
                        ? tokenElem.GetString()
                        : null;
                    return (port, token);
                }
            }
            catch
            {
            }
        }

        return (8771, null);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            wallctl — Contrôle CLI silencieux pour Wallpaper Dream (Stream Deck)

            Commandes :
              wallctl status
              wallctl show
              wallctl identify
              wallctl picker [screen]
              wallctl random all
              wallctl safe [screen]
              wallctl random <screen> [A|B|nom_dossier|index]
              wallctl prev <screen>
              wallctl next <screen>
              wallctl lock <screen> [on|off]
              wallctl apply-all <path>
              wallctl span <path>
              wallctl scene list
              wallctl scene apply <name|id>
              wallctl scene save <name>
              wallctl cursor next
              wallctl cursor prev
              wallctl cursor screen <screen>
              wallctl timer pause | resume | toggle

            Options :
              --port <n>         Forcer le port API (sinon lecture automatique de runtime.json / 8771)
              --token <tok>      Forcer le jeton API (sinon lecture automatique de runtime.json)
              --data-dir <path>  Dossier de données personnalisé pour localiser runtime.json
            """);
    }
}
