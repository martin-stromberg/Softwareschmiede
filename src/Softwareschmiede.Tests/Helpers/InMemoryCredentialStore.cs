using System.Collections.Concurrent;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Tests.Helpers;

/// <summary>Flüchtiger <see cref="ICredentialStore"/> für Tests, die Plugin-Einstellungen
/// (z. B. den Session-Modus) ohne den echten Windows-Credential-Store schreiben und lesen müssen.</summary>
internal sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public string? GetCredential(string target) => _values.TryGetValue(target, out var value) ? value : null;

    /// <inheritdoc/>
    public void SetCredential(string target, string value) => _values[target] = value;

    /// <inheritdoc/>
    public void DeleteCredential(string target) => _values.TryRemove(target, out _);
}
