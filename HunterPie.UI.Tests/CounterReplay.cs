using HunterPie.Core.Domain;
using HunterPie.UI.Diagnostics;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    // Opt-in microbenchmark. Each round starts the next producer burst while
    // the consumer takes the previous interval, then drains once at the end.
    private static void ReplayCounters()
    {
        const int rounds = 100, burst = 2048;
        var names = new string[128];
        for (int i = 0; i < names.Length; i++)
            names[i] = $"Scanner.Method{i}";
        for (int run = 0; run < 6; run++)
        {
            var counters = new PerformanceCounters();
            using var output = new StringWriter();
            using var barrier = new Barrier(2);
            long[] latency = new long[rounds * burst];
            long producerBytes = 0;
            Task producer = Task.Factory.StartNew(() =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < rounds; i++)
                {
                    barrier.SignalAndWait();
                    for (int j = 0; j < burst; j++)
                    {
                        long start = Stopwatch.GetTimestamp();
                        counters.RecordMethod(new ScanMeasurement(names[j % names.Length], TimeSpan.FromTicks(10), null, false, false));
                        latency[i * burst + j] = Stopwatch.GetTimestamp() - start;
                    }
                    barrier.SignalAndWait();
                }
                producerBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }, TaskCreationOptions.LongRunning);
            long initial = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < rounds; i++)
            {
                barrier.SignalAndWait();
                counters.Take("2026-01-01T00:00:00Z", "Rise", output);
                barrier.SignalAndWait();
            }
            producer.GetAwaiter().GetResult();
            counters.Stop();
            counters.Take("2026-01-01T00:00:00Z", "Rise", output);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - initial + producerBytes;
            Array.Sort(latency);
            double Micros(int index) => latency[index] * 1e6 / Stopwatch.Frequency;
            Console.WriteLine($"REPLAY {run} p99_us={Micros(latency.Length * 99 / 100):F3} p999_us={Micros(latency.Length * 999 / 1000):F3} max_us={Micros(latency.Length - 1):F3} csv={Encoding.UTF8.GetByteCount(output.ToString())} allocated={allocated}");
        }
    }
}
