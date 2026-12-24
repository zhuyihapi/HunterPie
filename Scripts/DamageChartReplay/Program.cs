using HunterPie.UI.Overlay.Widgets.Damage.Controllers;
using LiveCharts;
using LiveCharts.Defaults;
using LiveCharts.Wpf;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length != 2 || args[0] is not ("legacy" or "bounded") ||
            (args[1] is not ("show" or "profile" or "handlers") && (!int.TryParse(args[1], out int runs) || runs < 1)))
        {
            Console.Error.WriteLine("Usage: Replay <legacy|bounded> <run-count|show|profile|handlers>");
            Environment.ExitCode = 2;
            return;
        }

        if (args[1] == "show")
        {
            Console.WriteLine("variant,run,history,firstShowMs");
            for (int run = 1; run <= 3; run++)
                foreach (bool rolling in new[] { false, true })
                    Run(args[0], run, 1, rolling, show: true);
            return;
        }
        if (args[1] == "handlers")
        {
            Console.WriteLine("variant,mode,history,window,pointHandlers");
            for (int mode = 0; mode <= 2; mode++)
                foreach (bool rolling in new[] { false, true })
                    Run(args[0], 1, mode, rolling, inspect: true);
            return;
        }
        Console.WriteLine("variant,run,mode,history,window,updates,retained,plotted,updateUs,layoutUs,bytesPerUpdate,gen2,pauseMs,renderGapP95Ms,renderGapMaxMs");
        if (args[1] == "profile")
        {
            Run(args[0], 1, 2, false, 2);
            System.Threading.Thread.Sleep(2000); // allow EventPipe rundown after window two
            return;
        }
        for (int run = 1; run <= int.Parse(args[1]); run++)
        {
            int[] modes = [0, 1, 2];
            if (run % 2 == 0) Array.Reverse(modes);
            foreach (int mode in modes)
                foreach (bool rolling in new[] { run % 2 == 0, run % 2 != 0 })
                    Run(args[0], run, mode, rolling);
        }
    }

    private static void Run(string variant, int run, int mode, bool rolling, int windows = 5, bool show = false, bool inspect = false)
    {
        var series = new SeriesCollection();
        var chart = new CartesianChart
        {
            Series = series, Height = 120, DisableAnimations = true, Hoverable = false, DataTooltip = null,
            Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed
        };
        var y = new Axis { MinValue = 0, MaxValue = 5 };
        chart.AxisY.Add(y);
        chart.AxisX.Add(new Axis { ShowLabels = false });
        var panel = new StackPanel { Visibility = mode == 0 ? Visibility.Collapsed : Visibility.Visible };
        var bars = new ProgressBar[8];
        var old = new ChartValues<ObservablePoint>[8];
        var plots = new DamagePlot[8];
        for (int i = 0; i < 8; i++)
        {
            panel.Children.Add(bars[i] = new ProgressBar { Height = 12 });
            old[i] = new();
            var line = new LineSeries { Values = old[i], PointGeometry = null, LineSmoothness = 0,
                StrokeThickness = 1, Fill = Brushes.Transparent, Stroke = Brushes.Orange };
            if (variant == "bounded") plots[i] = new DamagePlot(line);
            series.Add(line);
        }
        panel.Children.Add(chart);
        var root = new Grid { Width = 400, Height = 240 };
        root.Children.Add(panel);
        var bitmap = new RenderTargetBitmap(400, 240, 96, 96, PixelFormats.Pbgra32);
        int[] damage = new int[8];
        double[] gaps = new double[360];
        long last = Stopwatch.GetTimestamp();
        for (int window = 0; window <= windows; window++)
        {
            int count = window == 0 ? 1 : 360;
            long startBytes = GC.GetTotalAllocatedBytes(true);
            int gen = GC.CollectionCount(2);
            var pause = GC.GetTotalPauseDuration();
            double update = 0, layout = 0;
            int retained = 0, displayed = 0;
            for (int j = 0; j < count; j++)
            {
                int tick = (window - 1) * 360 + j + 1;
                double time = window == 0 ? 0 : tick * 0.5;
                long start = Stopwatch.GetTimestamp();
                double peak = 5;
                retained = displayed = 0;
                for (int i = 0; i < 8; i++)
                {
                    if (time > 0) damage[i] += (tick * 37 + i * 13) % 101;
                    bars[i].Value = damage[i] % 101;
                    double value = damage[i] / Math.Max(1, time);
                    if (variant == "bounded")
                    {
                        var plot = plots[i];
                        plot.Append(new Point(time, value), rolling ? 10 : double.PositiveInfinity);
                        peak = Math.Max(peak, plot.Maximum);
                        retained += plot.Count;
                        displayed += plot.Values.Count;
                        continue;
                    }
                    var points = old[i];
                    points.Add(new ObservablePoint(time, value));
                    while (rolling && time - points[0].X > 10) points.RemoveAt(0);
                    peak = Math.Max(peak, points.MaxBy(p => p.Y).Y);
                    retained += points.Count;
                    displayed += points.Count;
                }
                y.MaxValue = peak * 1.1;
                if (mode == 2 && time > 0) chart.Update(false, true);
                if (show) continue;
                long end = Stopwatch.GetTimestamp();
                update += Stopwatch.GetElapsedTime(start, end).TotalMicroseconds;
                root.Measure(new Size(400, 240));
                root.Arrange(new Rect(0, 0, 400, 240));
                root.UpdateLayout();
                layout += Stopwatch.GetElapsedTime(end).TotalMicroseconds;
                bitmap.Render(root);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                long now = Stopwatch.GetTimestamp();
                gaps[j] = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                last = now;
            }
            if (show) continue;
            // Close all measurement intervals before any post-processing.
            long endBytes = GC.GetTotalAllocatedBytes(true);
            int endGen = GC.CollectionCount(2);
            TimeSpan endPause = GC.GetTotalPauseDuration();
            if (inspect)
            {
                // Reflection allocates, so this pass never contributes timing or GC rows.
                int handlers = old.Sum(list => list.Sum(p => typeof(ObservablePoint)
                    .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Sum(f => (f.GetValue(p) as Delegate)?.GetInvocationList().Length ?? 0)));
                Console.WriteLine($"{variant},{mode},{(rolling ? "rolling" : "full")},{window},{handlers}");
                continue;
            }
            double bytes = (endBytes - startBytes) / (double)count;
            Array.Sort(gaps, 0, count);
            Console.WriteLine($"{variant},{run},{mode},{(rolling ? "rolling" : "full")},{window},{count},{retained},{(mode == 2 ? displayed : 0)},{update/count:F2},{layout/count:F2},{bytes:F1},{endGen-gen},{(endPause-pause).TotalMilliseconds:F2},{gaps[(int)Math.Ceiling(count*.95)-1]:F3},{gaps[count-1]:F3}");
            last = Stopwatch.GetTimestamp();
        }
        if (show)
        {
            long start = Stopwatch.GetTimestamp();
            chart.Visibility = Visibility.Visible;
            root.Measure(new Size(400, 240));
            root.Arrange(new Rect(0, 0, 400, 240));
            chart.Update(false, true);
            root.UpdateLayout();
            bitmap.Render(root);
            Console.WriteLine($"{variant},{run},{(rolling ? "rolling" : "full")},{Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2}");
        }
        series.Clear();
    }
}
