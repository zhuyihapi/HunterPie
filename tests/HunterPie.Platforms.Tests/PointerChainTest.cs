using HunterPie.Platforms.Windows.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace HunterPie.Platforms.Tests;

[TestClass]
public class PointerChainTest
{
    [TestMethod]
    public async Task ResolvesBothOffsetOrdersAndStopsOnNullOrFailure()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows desktop test");

        using var process = Process.GetCurrentProcess();
        var reader = new WindowsMemory(process.Handle);
        int size = IntPtr.Size;
        nint block = Marshal.AllocHGlobal(3 * size);
        try
        {
            Marshal.WriteIntPtr(block, block + size);
            Marshal.WriteIntPtr(block + size, block);
            Marshal.WriteIntPtr(block + 2 * size, 0);
            Assert.AreEqual(block, await reader.ReadAsync(block, Array.Empty<int>()));
            Assert.AreEqual(block + size, await reader.ReadAsync(block, new[] { 0, size }));
            Assert.AreEqual(block, await reader.ReadPtrAsync(block, new[] { size, size }));
            Assert.AreEqual(block + size, await reader.ReadPtrAsync(block + size, new[] { -size }));
            Assert.AreEqual(IntPtr.Zero, await reader.ReadAsync(block + 2 * size, new[] { size }));
            Assert.AreEqual(IntPtr.Zero, await reader.ReadPtrAsync(block, new[] { 2 * size, 0 }));
            Assert.AreEqual(IntPtr.Zero, await new WindowsMemory(0).ReadPtrAsync(block, new[] { 0 }));
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }
    }
}
