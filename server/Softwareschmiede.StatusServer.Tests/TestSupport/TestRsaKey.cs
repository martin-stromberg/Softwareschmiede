using System.Security.Cryptography;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Erzeugt frische RSA-Testschlüssel im PEM-Format.</summary>
internal static class TestRsaKey
{
    /// <summary>Erzeugt einen neuen 2048-Bit-RSA-Private-Key als PKCS#8-PEM.</summary>
    /// <returns>Der PEM-kodierte Private Key.</returns>
    internal static string CreatePrivateKeyPem()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportPkcs8PrivateKeyPem();
    }
}
