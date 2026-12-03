using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Tests.ServiceIntegration;

/// <summary>E2E-Test: Plugin-Einstellung speichern, verschlüsseln, beim Reload laden.</summary>
public sealed class PluginSettingsServiceIntegrationTests
{
    private readonly InMemoryCredentialStore _credentialStore = new();
    private readonly PluginSettingsService _sut;

    /// <summary>PluginSettingsServiceIntegrationTests.</summary>
    public PluginSettingsServiceIntegrationTests()
    {
        _sut = new PluginSettingsService(_credentialStore, NullLogger<PluginSettingsService>.Instance);
    }

    /// <summary>SetValue_SpeichertWert_UndGetValue_LaeadtIhn.</summary>
    [Fact]
    public void SetValue_SavesValue_AndGetValue_LoadsIt()
    {
        var plugin = new FakeSettingsPlugin("TestPlugin", "test.plugin");
        var field = new PluginSettingField("api_key", "API Key", PluginSettingFieldType.Secret);

        _sut.SetValue(plugin, field, "mein-api-schluessel");
        var loaded = _sut.GetValue(plugin, field);

        loaded.Should().Be("mein-api-schluessel");
    }

    /// <summary>HasValue_GibtFalse_OhneGespeichertenWert.</summary>
    [Fact]
    public void HasValue_ReturnsFalse_WithoutSavedValue()
    {
        var plugin = new FakeSettingsPlugin("LeeresPlugin", "empty.plugin");
        var field = new PluginSettingField("some_key", "Some Key");

        _sut.HasValue(plugin, field).Should().BeFalse();
    }

    /// <summary>HasValue_GibtTrue_NachSpeichern.</summary>
    [Fact]
    public void HasValue_ReturnsTrue_SaveAfter()
    {
        var plugin = new FakeSettingsPlugin("VollPlugin", "voll.plugin");
        var field = new PluginSettingField("token", "Token", PluginSettingFieldType.Secret);

        _sut.SetValue(plugin, field, "ein-token");
        _sut.HasValue(plugin, field).Should().BeTrue();
    }

    /// <summary>DeleteValue_EntferntGespeichertenWert.</summary>
    [Fact]
    public void DeleteValue_RemovesSavedValue()
    {
        var plugin = new FakeSettingsPlugin("DeletePlugin", "delete.plugin");
        var field = new PluginSettingField("to_delete", "To Delete");

        _sut.SetValue(plugin, field, "wird-gelöscht");
        _sut.DeleteValue(plugin, field);

        _sut.HasValue(plugin, field).Should().BeFalse();
    }

    /// <summary>Der SessionMode-Wert einer ACP-fähigen CLI übersteht den Speicher-/Lesezyklus unverändert.</summary>
    [Fact]
    public void SessionMode_Roundtrip()
    {
        var plugin = new FakeSettingsPlugin("Devin CLI", "Softwareschmiede.Devin");
        var field = new PluginSettingField("SessionMode", "Session-Modus", PluginSettingFieldType.Enum,
            EnumOptions: ["Konsole", "ACP"], DefaultValue: "Konsole");

        _sut.GetValue(plugin, field).Should().BeNull();
        _sut.SetValue(plugin, field, "ACP");

        _sut.GetValue(plugin, field).Should().Be("ACP");
    }

    /// <summary>GetValue_GibtNull_OhneGespeichertenWert.</summary>
    [Fact]
    public void GetValue_ReturnsNull_WithoutSavedValue()
    {
        var plugin = new FakeSettingsPlugin("NullPlugin", "null.plugin");
        var field = new PluginSettingField("missing_key", "Missing Key");

        _sut.GetValue(plugin, field).Should().BeNull();
    }
}

/// <summary>In-Memory Credential Store für Tests.</summary>
internal sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, string> _store = new();

    public string? GetCredential(string key) => _store.TryGetValue(key, out var v) ? v : null;

    /// <summary>SetCredential.</summary>
    public void SetCredential(string key, string value) => _store[key] = value;

    /// <summary>DeleteCredential.</summary>
    public void DeleteCredential(string key) => _store.Remove(key);
}

/// <summary>Fake-Plugin für Einstellungs-Tests.</summary>
internal sealed class FakeSettingsPlugin : IPlugin
{
    /// <summary>FakeSettingsPlugin.</summary>
    public FakeSettingsPlugin(string pluginName, string pluginPrefix)
    {
        PluginName = pluginName;
        PluginPrefix = pluginPrefix;
    }

    public string PluginName { get; }
    public string PluginPrefix { get; }
    public PluginType PluginType => PluginType.DevelopmentAutomation;

    /// <summary>IReadOnlyList.</summary>
    public IReadOnlyList<PluginSettingGroup> GetSettingGroups()
        => Array.Empty<PluginSettingGroup>();
}
