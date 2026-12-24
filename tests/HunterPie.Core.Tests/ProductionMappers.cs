using HunterPie.Internal.Initializers;
using System;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

internal static class ProductionMappers
{
    // MapFactory is process-wide and rejects duplicate registrations across test classes.
    private static readonly Lazy<Task> Registration = new(() => new MapperFactoryInitializer().Init());

    public static Task EnsureInitializedAsync() => Registration.Value;
}
