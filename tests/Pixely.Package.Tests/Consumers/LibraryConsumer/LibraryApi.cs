using Pixely;

namespace LibraryConsumer;

public static class LibraryApi
{
    public static PixelyException CreateException() => new("library built on the Pixely SDK");

#if PIXELY_PUBLISH
    public static bool IsPublish => true;
#else
    public static bool IsPublish => false;
#endif
}
