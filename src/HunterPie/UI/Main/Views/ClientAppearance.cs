using HunterPie.Core.Client;
using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace HunterPie.UI.Main.Views;

internal sealed record ClientAppearance(int Palette = 0, int Font = 0, bool Compact = false, bool Motion = false)
{
    private static readonly string FileName = ClientInfo.GetPathFor("Appearance.v1.json");
    internal static readonly string[] Fonts = ["Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Meiryo UI"];
    public static ClientAppearance Current { get; private set; } = Read();
    private static readonly string[][] Colors =
    [
        ["1C1F23","16181B","101214","F0F1F3","C4CAD2","9CA3AE","33373D","E9B35A"],
        ["242D39","19212D","101721","EFF6FF","C1D2EE","9AB1CF","36475D","83BCFF"],
        ["FFFFFF","F5F3EE","EAE8E3","1B2025","38414B","505965","CBC8BF","915015"]
    ];
    private static readonly string[] Keys = ["Background.Primary", "Background.Secondary", "Background.Tertiary",
        "Foreground.Primary", "Foreground.Secondary", "Foreground.Tertiary", "Border", "Accent"];

    public static SolidColorBrush Brush(int palette, int slot) =>
        new((Color)ColorConverter.ConvertFromString("#" + Colors[palette][slot]));

    private static ClientAppearance Read()
    {
        try
        {
            if (File.Exists(FileName) && JsonSerializer.Deserialize<ClientAppearance>(File.ReadAllText(FileName))
                is { Palette: >= 0 and <= 2, Font: >= 0 and <= 3 } prefs) return prefs;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    public bool Save()
    {
        try
        {
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Apply(Window window)
    {
        if (window == null) return;
        Current = this;
        window.FontFamily = new FontFamily(Fonts[Font] + ", Segoe UI, Microsoft YaHei UI");
        window.Resources["Font.Default"] = window.FontFamily;
        window.Resources["Brushes.HunterPie.Tab.Highlight"] = Brush(Palette, 0);
        window.FontSize = Compact ? 12 : 14;
        for (int i = 0; i < Keys.Length; i++)
            window.Resources["Brushes.HunterPie." + Keys[i]] = Brush(Palette, i);
        var tint = Brush(Palette, 7);
        tint.Opacity = .18;
        window.Resources["Brushes.HunterPie.Accent.Opacity"] = tint;
        window.Resources["Obsidian.ReducedMotion"] = Motion;
    }
}
