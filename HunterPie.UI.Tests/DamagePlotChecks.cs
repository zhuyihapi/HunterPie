using HunterPie.UI.Overlay.Widgets.Damage.Controllers;
using LiveCharts;
using LiveCharts.Wpf;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

internal static partial class Program
{
    private static void CheckDamagePlots()
    {
        var series = new SeriesCollection();
        var chart = new CartesianChart { Series = series, DisableAnimations = true, Hoverable = false };
        chart.Measure(new Size(400, 120));
        chart.Arrange(new Rect(0, 0, 400, 120));
        for (int hunt = 0; hunt < 2; hunt++)
        {
            var line = new LineSeries { PointGeometry = null, LineSmoothness = 0 };
            var plot = new DamagePlot(line);
            series.Add(line);
            var samples = new List<Point>();
            for (int i = 0; i <= 1800; i++)
            {
                var sample = new Point(i * 0.5, i == 490 ? 5000 : (i * 37 + hunt) % 101);
                samples.Add(sample);
                plot.Append(sample, double.PositiveInfinity);
                if (plot.Count != samples.Count || plot.Values.Count > 258 ||
                    plot.Values[0] != samples[0] || plot.Values[^1] != sample ||
                    plot.Maximum != samples.Max(p => p.Y) || plot.Maximum != plot.Values.Max(p => p.Y))
                    throw new InvalidOperationException($"Unexpected damage series at sample {i}");

                if (i < 256 && !plot.Values.SequenceEqual(samples))
                    throw new InvalidOperationException("Short history lost samples");
                if (i % 100 == 0)
                {
                    chart.Visibility = i % 200 == 0 ? Visibility.Visible : Visibility.Collapsed;
                    line.Visibility = i % 300 == 0 ? Visibility.Collapsed : Visibility.Visible;
                }
            }

            chart.Visibility = line.Visibility = Visibility.Visible;
            chart.Update(false, true);
            var mapped = plot.Values.GetPoints(line).Select(p => new Point(p.X, p.Y)).ToArray();
            Check(mapped.SequenceEqual(plot.Values) && mapped.SequenceEqual(mapped.OrderBy(p => p.X)) &&
                mapped.All(samples.Contains), "LiveCharts maps original damage samples in time order");
            foreach (var bucket in samples.Skip(1).Chunk(16))
            {
                if (!mapped.Contains(bucket.MinBy(p => p.Y)) || !mapped.Contains(bucket.MaxBy(p => p.Y)))
                    throw new InvalidOperationException("Missing bucket extremum");
            }

            for (int i = 1801; i < 2400; i++)
            {
                var point = new Point(i * 0.5, i % 103);
                samples.Add(point);
                plot.Append(point, 10);
                var expected = samples.TakeLast(21).ToArray();
                if (plot.Count != 21 || !plot.Values.SequenceEqual(expected) || plot.Maximum != expected.Max(p => p.Y))
                    throw new InvalidOperationException("Rolling chart differs from exact history");
            }
            chart.Update(false, true);
            Check(plot.Values.GetPoints(line).Count() == 21, "rolling window includes both boundary samples");
            series.Remove(line);
            var replacement = new LineSeries();
            var fresh = new DamagePlot(replacement);
            series.Add(replacement);
            fresh.Append(new Point(1200, 7), double.PositiveInfinity);
            chart.Update(false, true);
            Check(fresh.Count == 1 && fresh.Maximum == 7, "replacement starts independent history");
            series.Clear();
            chart.Update(false, true);
        }
    }
}
