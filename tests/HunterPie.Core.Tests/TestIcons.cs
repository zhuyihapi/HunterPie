using System;

namespace HunterPie.Core.Tests;

internal static class TestIcons
{
    // A valid 1x1 grayscale PNG with alpha. Each caller gets its own buffer.
    public static byte[] CreatePng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
}
