using System.Runtime.CompilerServices;

namespace HostedConsumer;

// Compiled only with HostedConsumerReferencesLibrary=true. A module initializer runs before the generated Main, so the line appears
// whatever Configure and OnException do.
static class PublishProbe
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Report()
    {
#if PIXELY_PUBLISH
        bool isPublish = true;
#else
        bool isPublish = false;
#endif
        Console.WriteLine($"Publish: app {isPublish}, library {LibraryConsumer.LibraryApi.IsPublish}.");
    }
}
