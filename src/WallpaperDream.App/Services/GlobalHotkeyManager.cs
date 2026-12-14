using System.Windows.Interop;
using WallpaperDream.Core.Models;
using WallpaperDream.Core.Native;
using WallpaperDream.Core.Services;

namespace WallpaperDream.App.Services;

public sealed class GlobalHotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, string> _idToAction = [];
    private int _nextId = 100;

    public Dictionary<string, string> ErrorsByAction { get; } = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? HotkeyPressed;

    public GlobalHotkeyManager()
    {
        var parameters = new HwndSourceParameters("WallpaperDreamHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public void RegisterAll(IEnumerable<HotkeyBinding> bindings)
    {
        UnregisterAll();
        ErrorsByAction.Clear();

        var seenGestures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var binding in bindings)
        {
            if (string.IsNullOrWhiteSpace(binding.Gesture))
            {
                continue;
            }

            if (!HotkeyInterop.TryParseGesture(binding.Gesture, out var mods, out uint vk, out string normalized))
            {
                ErrorsByAction[binding.ActionId] = Loc.T("Invalid key combination", "Combinaison invalide");
                continue;
            }

            if (!HotkeyInterop.IsSafeGlobalHotkey(mods, vk))
            {
                ErrorsByAction[binding.ActionId] = Loc.T(
                    "Unsafe bare key — add Ctrl, Alt, or Win (or use F1–F24)",
                    "Touche seule risquée — ajoute Ctrl, Alt ou Win (ou utilise F1–F24)");
                continue;
            }

            if (seenGestures.TryGetValue(normalized, out string? existingLabel))
            {
                ErrorsByAction[binding.ActionId] = Loc.T(
                    $"Duplicate with \"{existingLabel}\"",
                    $"Doublon interne avec « {existingLabel} »");
                continue;
            }

            int id = _nextId++;
            uint modFlags = (uint)(mods | HotkeyInterop.HotkeyModifiers.NoRepeat);
            if (!HotkeyInterop.RegisterHotKey(_source.Handle, id, modFlags, vk))
            {
                ErrorsByAction[binding.ActionId] = Loc.T(
                    "Already used by Windows or another app",
                    "Déjà pris par Windows ou une autre application");
                continue;
            }

            seenGestures[normalized] = binding.Label;
            _idToAction[id] = binding.ActionId;
        }
    }

    public void UnregisterAll()
    {
        foreach (int id in _idToAction.Keys)
        {
            HotkeyInterop.UnregisterHotKey(_source.Handle, id);
        }
        _idToAction.Clear();
        _nextId = 100;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyInterop.WmHotkey)
        {
            int id = wParam.ToInt32();
            if (_idToAction.TryGetValue(id, out string? actionId))
            {
                handled = true;
                HotkeyPressed?.Invoke(actionId);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
