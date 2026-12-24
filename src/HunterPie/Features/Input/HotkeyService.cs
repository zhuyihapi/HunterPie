using HunterPie.Core.Input;
using HunterPie.Core.Observability.Logging;
using HunterPie.Platforms.Windows.Api.User;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace HunterPie.Features.Input;

internal class HotkeyService : IHotkeyService, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private readonly ILogger _logger = LoggerFactory.Create();
    private readonly Dictionary<int, Action> _hotkeys = new();
    private readonly HashSet<int> _pendingRemoval = new();
    private readonly Func<nint, int, int, int, bool> _register;
    private readonly Func<nint, int, bool> _unregister;
    private int _nextId;
    private HwndSource? _source;
    private nint _handle;
    private bool _disposed;

    public HotkeyService() : this(0, User32.RegisterHotKey, User32.UnregisterHotKey) { }

    internal HotkeyService(nint handle, Func<nint, int, int, int, bool> register, Func<nint, int, bool> unregister)
    {
        _handle = handle;
        _register = register;
        _unregister = unregister;
    }

    internal void Setup(HwndSource source)
    {
        if (_source != null || _disposed)
            return;
        _handle = source.Handle;
        source.AddHook(HwndHook);
        _source = source;
    }

    public int Register(string hotkey, Action callback)
    {
        if (ParseHotkeyFrom(hotkey) is not { } combination)
        {
            _logger.Error($"{hotkey} is not a valid hotkey");
            return -1;
        }

        if (combination is (0, 0))
            return 0;

        if (_disposed || _handle == 0)
            return -1;

        // Do not immediately reuse an ID with a queued WM_HOTKEY.
        RetryRemovals();
        for (int i = 0; i < 0xbfff; i++)
        {
            int id = _nextId = _nextId % 0xbfff + 1;
            if (_hotkeys.ContainsKey(id) || _pendingRemoval.Contains(id))
                continue;

            if (!_register(_handle, id, combination.Item1, combination.Item2))
            {
                _logger.Error($"Failed to register hotkey: {Marshal.GetLastWin32Error()}");
                return -1;
            }
            _hotkeys.Add(id, callback);
            return id;
        }
        return -1;
    }

    public void Unregister(int id)
    {
        if (_hotkeys.Remove(id))
            Release(id);
    }

    private void Release(int id)
    {
        if (_unregister(_handle, id))
            _pendingRemoval.Remove(id);
        else
        {
            _pendingRemoval.Add(id);
            _logger.Error($"Failed to unregister hotkey: {Marshal.GetLastWin32Error()}");
        }
    }

    private void RetryRemovals()
    {
        foreach (int id in _pendingRemoval.ToArray())
            Release(id);
    }

    internal bool Dispatch(int id)
    {
        if (_disposed || !_hotkeys.TryGetValue(id, out Action? callback))
            return false;

        callback();
        return true;
    }

    private nint HwndHook(nint _, int message, nint wParam, nint __, ref bool handled)
    {
        if (message == WM_HOTKEY && Dispatch((int)wParam))
            handled = true;
        return IntPtr.Zero;
    }

    private static (int, int)? ParseHotkeyFrom(string keys)
    {
        if (keys == "None")
            return (0, 0);

        string[] combination = keys.Split("+");
        int modifier = 0x4000;

        int actualKey = 0;
        foreach (string key in combination)
            switch (key)
            {
                case "Alt":
                    modifier |= 0x0001;
                    break;
                case "Ctrl":
                    modifier |= 0x0002;
                    break;
                case "Shift":
                    modifier |= 0x0004;
                    break;
                default:
                    try
                    {
                        string parsedKey = CheckAndConvert(key);
                        actualKey = (int)Enum.Parse(typeof(KeyboardKeys), parsedKey);
                        break;
                    }
                    catch
                    {
                        return null;
                    }

            }

        return actualKey == 0 ? null : (modifier, actualKey);
    }

    private static string CheckAndConvert(string key)
    {
        string[] numbers = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
        return numbers.Contains(key) ? $"D{key}" : key;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (int id in _hotkeys.Keys.ToArray())
            Unregister(id);
        RetryRemovals();
        _source?.RemoveHook(HwndHook);
        _source = null;
        _handle = 0;
    }
}