using HunterPie.Features.Statistics.Services;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HunterPie.Features.Statistics;

public partial class HuntHistoryView
{
    private const double Left = 56;
    private const double Floor = 138;
    private readonly Line _cursor = new() { Y1 = 8, Y2 = Floor, StrokeThickness = 1, Opacity = .7 };
    private readonly Ellipse _dot = new() { Width = 9, Height = 9 };
    private DamageSample[] _points = [];
    private double[][] _series = [];
    private double _maximum;
    private double Span => Math.Max(1, Plot.ActualWidth - Left - 20);
    private double X(double seconds) => Left + Span * seconds / _points[^1].Seconds;
    private double Y(double value) => Floor - (Floor - 8) * value / _maximum;

    private void SetupPlot()
    {
        TrendTitle.Text = Texts[1];
        Mode.ItemsSource = new[] { "DPS · 10 s", "Σ " + Texts[3] };
        Mode.SelectedIndex = 0;
        Compare.Content = Texts[2];
        Compare.Click += (_, _) => DrawPlot();
        Mode.SelectionChanged += (_, _) => DrawPlot();
        Plot.SizeChanged += (_, _) => DrawPlot();
        Plot.MouseMove += (_, e) => Inspect(e.GetPosition(Plot).X);
        Plot.MouseLeave += (_, _) => Inspect(double.PositiveInfinity);
    }

    internal static double[][] Series(DamageSample[] points, int members, bool dps)
    {
        var lines = Enumerable.Range(0, members + 1).Select(_ => new double[points.Length]).ToArray();
        int from = 0;
        for (int i = 0; i < points.Length; i++)
        {
            while (from < i && points[i].Seconds - points[from + 1].Seconds >= 10) from++;
            double elapsed = points[i].Seconds - points[from].Seconds;
            for (int m = 0; m < members; m++)
            {
                double value = points[i].Values[m];
                if (dps) value = elapsed > 0 ? Math.Max(0, value - points[from].Values[m]) / elapsed : 0;
                lines[m + 1][i] = value;
                lines[0][i] += value;
            }
        }
        return lines;
    }

    private void DrawPlot()
    {
        Plot.Children.Clear();
        Legend.Children.Clear();
        _points = [];
        if (Hunts.SelectedItem is not Entry entry) return;
        var h = entry.Hunt;
        bool valid = h.Timeline is { Length: >= 2 } points && points[^1]?.Seconds > 0 &&
            points.All(p => p?.Values?.Length == h.Members.Length && p.Seconds >= 0 && p.Seconds <= h.Seconds);
        Plot.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
        Mode.IsEnabled = Compare.IsEnabled = valid;
        Readout.Text = valid ? "" : Texts[17];
        if (!valid || Plot.ActualWidth < 100) return;
        _points = h.Timeline!;
        _series = Series(_points, h.Members.Length, Mode.SelectedIndex == 0);
        double peak = Math.Max(1, _series[0].Max());
        double step = Math.Pow(10, Math.Floor(Math.Log10(peak)) - 1);
        _maximum = Math.Ceiling(peak / (step * 4)) * step * 4;
        for (int i = 0; i <= 4; i++)
        {
            double value = _maximum * i / 4;
            var grid = new Line { X1 = Left, X2 = Left + Span, Y1 = Y(value), Y2 = Y(value), StrokeThickness = 1 };
            grid.SetResourceReference(Shape.StrokeProperty, "Brushes.HunterPie.Border");
            Plot.Children.Add(grid);
            LabelAt(value >= 10000 ? $"{value / 1000:0.#}k" : $"{value:0.#}", 0, Y(value) - 8);
            double t = _points[^1].Seconds * i / 4;
            LabelAt(TimeLabel(t), X(t) - 17, Floor + 6);
        }

        var ink = (Brush)FindResource("Brushes.HunterPie.Foreground.Primary");
        for (int line = Compare.IsChecked == true ? _series.Length - 1 : 0; line >= 0; line--)
        {
            var curve = new Polyline
            {
                Stroke = line == 0 ? ink : new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors[(line - 1) % Colors.Length])),
                StrokeThickness = line == 0 ? 2.4 : 1.6, StrokeLineJoin = PenLineJoin.Round
            };
            if (line > 0)
            {
                var m = h.Members[line - 1];
                string name = HideNames || string.IsNullOrWhiteSpace(m.Name) ? $"#{line}" : m.Name;
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,14,3) };
                item.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = curve.Stroke, Margin = new Thickness(0,0,5,0) });
                item.Children.Add(new TextBlock { Text = name, MaxWidth = 85, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name, FontSize = 12 });
                item.Children.Add(new TextBlock { Width = 51, FontSize = 12, TextAlignment = TextAlignment.Right });
                Legend.Children.Insert(0, item);
            }
            for (int i = 0; i < _points.Length; i++)
                curve.Points.Add(new Point(X(_points[i].Seconds), Y(_series[line][i])));
            if (line == 0)
            {
                var area = new Polygon { Points = curve.Points.Clone(), Fill = new LinearGradientBrush(
                    Color.FromArgb(78, 74, 194, 178), Color.FromArgb(0, 74, 194, 178), 90) };
                area.Points.Add(new Point(Left + Span, Floor));
                area.Points.Add(new Point(X(_points[0].Seconds), Floor));
                Plot.Children.Insert(0, area);
            }
            Plot.Children.Add(curve);
        }
        _cursor.Stroke = _dot.Fill = ink;
        Plot.Children.Add(_cursor);
        Plot.Children.Add(_dot);
        Inspect(double.PositiveInfinity);
    }

    private static string TimeLabel(double seconds) => $"{(int)(seconds / 60):00}:{(int)(seconds % 60):00}";

    internal void Inspect(double x)
    {
        if (_points.Length == 0 || Hunts.SelectedItem is not Entry entry) return;
        int i = _points.Length - 1;
        if (double.IsFinite(x))
        {
            int lo = 0, hi = i;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (x > (X(_points[mid].Seconds) + X(_points[mid + 1].Seconds)) / 2) lo = mid + 1;
                else hi = mid;
            }
            i = lo;
        }
        var t = _points[i].Seconds;
        _cursor.X1 = _cursor.X2 = X(t);
        Canvas.SetLeft(_dot, X(t) - 4.5);
        Canvas.SetTop(_dot, Y(_series[0][i]) - 4.5);
        string Format(double v) => Mode.SelectedIndex == 0 ? $"{v:N1} DPS" : $"{v:N0}";
        Readout.Text = $"{TimeLabel(t)}     •     {Texts[1]}   {Format(_series[0][i])}";
        for (int j = 0; j < Legend.Children.Count; j++)
        {
            var item = (StackPanel)Legend.Children[j];
            ((TextBlock)item.Children[2]).Text = _series[j + 1][i].ToString(Mode.SelectedIndex == 0 ? "N1" : "N0");
        }
    }

    private void LabelAt(string value, double x, double y)
    {
        var label = new TextBlock { Text = value, FontSize = 11 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Brushes.HunterPie.Foreground.Tertiary");
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        Plot.Children.Add(label);
    }
}
