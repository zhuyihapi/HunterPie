using LiveCharts;
using LiveCharts.Configurations;
using LiveCharts.Wpf;
using System.Collections.Generic;
using System.Windows;

namespace HunterPie.UI.Overlay.Widgets.Damage.Controllers;

// Owned by one member on the UI dispatcher. Keep acquisition independent of
// display resolution so changing the window can recover the exact recent tail.
internal sealed class DamagePlot
{
    private const int Buckets = 128;
    private readonly Queue<Point> _history = new();
    private readonly LinkedList<Point> _peaks = new();
    private readonly List<Point> _display = new(2 * Buckets + 2);
    private int _width = 1;
    // The final bucket starts at _tail. _end excludes the temporary latest point.
    private int _tail;
    private int _end;
    private (int Index, Point Point) _low, _high;

    internal LineSeries Series { get; }
    internal ChartValues<Point> Values { get; } = new();
    internal int Count => _history.Count;
    internal double Maximum => _peaks.First?.Value.Y ?? 0;

    internal DamagePlot(LineSeries line)
    {
        Series = line;
        line.Configuration = Mappers.Xy<Point>().X(p => p.X).Y(p => p.Y);
        line.Values = Values;
    }

    internal void Append(Point point, double window)
    {
        _history.Enqueue(point);
        // A newer equal or higher sample always outlives the old candidate.
        while (_peaks.Last is { } last && last.Value.Y <= point.Y)
            _peaks.RemoveLast();
        _peaks.AddLast(point);

        int expired = 0;
        while (_history.Count > 1 && point.X - _history.Peek().X > window)
        {
            _history.Dequeue();
            expired++;
        }
        while (_peaks.Count > 1 && point.X - _peaks.First.Value.X > window)
            _peaks.RemoveFirst();

        int width = 1;
        if (double.IsPositiveInfinity(window) && Count > 2 * Buckets)
        {
            width = 4;
            while (Count > Buckets * width)
                width *= 2;
        }

        // Rebuild only on a resolution change or a jump across multiple samples.
        if (width != _width || expired > 1)
        {
            if (expired > 2 * Buckets)
                _history.TrimExcess();
            _width = width;
            _display.Clear();
            int index = 0;
            foreach (Point sample in _history)
                Project(sample, index++);
            Values.Clear();
            Values.AddRange(_display);
            if (width == 1)
                _display.Clear();
            return;
        }

        if (width == 1)
        {
            if (expired != 0)
                Values.RemoveAt(0);
            Values.Add(point);
            return;
        }

        Project(point, Count - 1);
        // Only the incomplete bucket and the right endpoint can change.
        while (Values.Count > _display.Count)
            Values.RemoveAt(Values.Count - 1);
        for (int i = _tail; i < _display.Count; i++)
        {
            if (i == Values.Count)
                Values.Add(_display[i]);
            else if (Values[i] != _display[i])
                Values[i] = _display[i];
        }
    }

    private void Project(Point point, int index)
    {
        if (_width == 1)
        {
            _display.Add(point);
            return;
        }

        if (index == 0)
        {
            _display.Add(point);
            _end = 1;
            return;
        }

        if ((index - 1) % _width == 0)
        {
            _tail = _end;
            _low = _high = (index, point);
        }
        else
        {
            if (point.Y < _low.Point.Y) _low = (index, point);
            if (point.Y > _high.Point.Y) _high = (index, point);
        }

        _display.RemoveRange(_tail, _display.Count - _tail);
        var (first, second) = _low.Index <= _high.Index ? (_low, _high) : (_high, _low);
        _display.Add(first.Point);
        if (first.Index != second.Index)
            _display.Add(second.Point);
        _end = _display.Count;
        if (second.Index != index)
            _display.Add(point);
    }
}
