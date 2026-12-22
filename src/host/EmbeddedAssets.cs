using System.Reflection;

namespace LumiaSecondScreen;

internal static class EmbeddedAssets
{
    private static readonly Dictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static byte[] Get(string fileName)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(fileName, out var cached)) return cached;
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("LumiaSecondScreen.web." + fileName)
                ?? throw new FileNotFoundException("缺少内嵌的网页资源：" + fileName);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] bytes = memory.ToArray();
            Cache[fileName] = bytes;
            return bytes;
        }
    }
}
