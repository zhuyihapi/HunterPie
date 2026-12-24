using System;

namespace HunterPie.Core.Domain.Memory;

/// <summary>Complete synchronous reads for bounded batches on a worker thread.</summary>
public interface IMemoryBlockReader
{
    bool TryRead<T>(nint address, Span<T> destination) where T : unmanaged;
}

public interface IMemoryAsync : IMemoryReaderAsync, IMemoryWriterAsync, IMemoryBlockReader
{

}