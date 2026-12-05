using System.Text;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Hilfsmethoden für byteorientierte Testprüfungen.</summary>
internal static class BinaryTestHelpers
{
    /// <summary>Prüft, ob ein UTF-8-Text byteweise in einer Binärdatei oder einem Puffer enthalten ist.</summary>
    /// <param name="haystack">Der zu durchsuchende Puffer.</param>
    /// <param name="needle">Der UTF-8-Text.</param>
    /// <returns><see langword="true"/>, wenn die Bytefolge enthalten ist.</returns>
    internal static bool ContainsUtf8(byte[] haystack, string needle)
    {
        var needleBytes = Encoding.UTF8.GetBytes(needle);
        for (var i = 0; i <= haystack.Length - needleBytes.Length; i++)
        {
            var matches = true;
            for (var j = 0; j < needleBytes.Length; j++)
            {
                if (haystack[i + j] != needleBytes[j])
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
                return true;
        }

        return false;
    }
}
