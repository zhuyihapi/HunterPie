using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Platforms.Tests;

[TestClass]
public class ReadReplayTest
{
    [DllImport("kernel32.dll")]
    private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protection);

    [DllImport("kernel32.dll")]
    private static extern bool VirtualFree(nint address, nuint size, uint type);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Pair(int A, int B);

    [TestMethod]
    public async Task CompleteAndCrossPageReads()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows only");
        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        nuint page = (nuint)Environment.SystemPageSize;
        nint block = VirtualAlloc(0, page * 2, 0x2000, 1);
        Assert.AreNotEqual(0L, (long)block);
        try
        {
            Assert.AreEqual(block, VirtualAlloc(block, page, 0x1000, 4));
            nint edge = block + (int)page - 4;
            Marshal.WriteInt32(edge, 65);
            Assert.AreEqual("A", await reader.ReadAsync(edge, 4));
            Assert.AreEqual(65, await reader.ReadAsync<int>(edge));
            Assert.AreEqual(65, (await reader.ReadAsync<Pair>(edge - 4)).B);
            int[] reused = [12, 34];
            Assert.IsFalse(reader.TryRead<int>(edge, reused));
            CollectionAssert.AreEqual(new int[2], reused);
            Assert.IsNull(await reader.TryReadArrayAsync<int>(edge, 2));
            Assert.AreEqual("", await reader.ReadAsync(edge, 8));
            Assert.AreEqual(0, (await reader.ReadAsync<Pair>(edge)).A);
            CollectionAssert.AreEqual(new int[2], await reader.ReadAsync<int>(edge, 2));
            Assert.AreEqual(0, await reader.ReadAsync<int>(0));

            if (Environment.GetEnvironmentVariable("HUNTERPIE_READ_REPLAY") == "1")
                await Task.Run(() => Replay(reader, block));
        }
        finally
        {
            VirtualFree(block, 0, 0x8000);
        }
    }

    // Compare identical sequential demands on one worker. Delay models a slow
    // dependency every eighth group, outside the native call in all variants.
    private static async Task Replay(WindowsMemory reader, nint block)
    {
        for (int i = 0; i < 16; i++)
            Marshal.WriteInt32(block, i * 4, i + 1);
        int[] buffer = new int[16];
        foreach (bool slow in new[] { false, true })
        for (int run = 0; run <= 3; run++)
        foreach (int mode in run % 2 == 0 ? new[] { 2, 1, 0 } : new[] { 0, 1, 2 })
        {
            double[] times = new double[512];
            long before = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            int sum = 0;
            for (int group = 0; group < times.Length; group++)
            {
                long tick = Stopwatch.GetTimestamp();
                if (slow && group % 8 == 0)
                    Thread.Sleep(1);
                if (mode == 2 && !reader.TryRead<int>(block, buffer))
                    Assert.Fail();
                for (int i = 0; i < buffer.Length; i++)
                {
                    nint address = block + 4 * i;
                    if (mode == 0)
                        buffer[i] = await reader.ReadAsync<int>(address);
                    if (mode == 1 && !reader.TryRead<int>(address, buffer.AsSpan(i, 1)))
                        Assert.Fail();
                    sum += buffer[i];
                }
                times[group] = Stopwatch.GetElapsedTime(tick).TotalMicroseconds;
            }
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long bytes = GC.GetTotalAllocatedBytes(true) - before;
            Assert.AreEqual(136 * times.Length, sum);
            Array.Sort(times);
            Console.WriteLine(FormattableString.Invariant($"READ,{slow},{run},{mode},{ms:F3},{times[506]:F3},{bytes}"));
        }
    }
}
