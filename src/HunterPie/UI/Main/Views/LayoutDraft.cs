using HunterPie.Core.Settings;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HunterPie.UI.Main.Views;

internal readonly record struct Placement(double X, double Y, double Scale, double Opacity, bool Enabled)
{
    public static Placement Read(IWidgetSettings widget) => new(widget.Position.X, widget.Position.Y,
        widget.Scale.Current, widget.Opacity.Current, widget.Enabled.Value);

    public Placement Limit(IWidgetSettings widget) => new(
        double.IsFinite(X) ? Math.Clamp(X, -65536, 65536) : 0,
        double.IsFinite(Y) ? Math.Clamp(Y, -65536, 65536) : 0,
        Math.Clamp(Scale, widget.Scale.Min, widget.Scale.Max),
        Math.Clamp(Opacity, widget.Opacity.Min, widget.Opacity.Max), Enabled);
}

internal sealed record Layer(string Key, string Name, int Tab, IWidgetSettings Widget)
{
    public bool Locked { get; set; }
    public bool Equals(Layer? other) => other != null && Key == other.Key && Tab == other.Tab &&
        Name == other.Name && ReferenceEquals(Widget, other.Widget);
    public override int GetHashCode() => HashCode.Combine(Key, Tab, Name, Widget);
    public override string ToString() => Name;
}

// History stores one snapshot per gesture. Only write fields changed in this draft,
// so edits in the game or settings page survive a later apply.
internal sealed class LayoutDraft(Layer[] layers)
{
    public Layer[] Layers { get; } = layers;
    private Placement[] _original = layers.Select(l => Placement.Read(l.Widget)).ToArray();
    private readonly List<Placement[]> _history = [layers.Select(l => Placement.Read(l.Widget)).ToArray()];
    private int _cursor;
    public Placement this[int index] => _history[_cursor][index];
    public bool Dirty => !_original.SequenceEqual(_history[_cursor]);
    public bool CanUndo => _cursor > 0;
    public bool CanRedo => _cursor + 1 < _history.Count;
    public void Undo() { if (CanUndo) _cursor--; }
    public void Redo() { if (CanRedo) _cursor++; }

    public void Set(int index, Placement value, bool continuing = false)
        => Change((i, old) => i == index ? value : old, continuing);

    public void Change(Func<int, Placement, Placement> transform, bool continuing = false)
    {
        var current = _history[_cursor];
        var next = current.Select((p, i) => Layers[i].Locked ? p : transform(i, p).Limit(Layers[i].Widget)).ToArray();
        if (current.SequenceEqual(next)) return;
        _history.RemoveRange(_cursor + 1, _history.Count - _cursor - 1);
        if (continuing && _cursor > 0) _history[_cursor] = next;
        else
        {
            _history.Add(next);
            if (_history.Count > 128) _history.RemoveAt(0);
            else _cursor++;
        }
    }

    public void Reset(int index) => Set(index, _original[index]);

    public void Reload()
    {
        _original = Layers.Select(l => Placement.Read(l.Widget)).ToArray();
        _history.Clear();
        _history.Add(_original);
        _cursor = 0;
    }

    public void Apply()
    {
        for (int i = 0; i < Layers.Length; i++)
        {
            var widget = Layers[i].Widget;
            var old = _original[i];
            var next = this[i];
            if (old.X != next.X) widget.Position.X = next.X;
            if (old.Y != next.Y) widget.Position.Y = next.Y;
            if (old.Scale != next.Scale) widget.Scale.Current = next.Scale;
            if (old.Opacity != next.Opacity) widget.Opacity.Current = next.Opacity;
            if (old.Enabled != next.Enabled) widget.Enabled.Value = next.Enabled;
        }
        Reload();
    }
}
