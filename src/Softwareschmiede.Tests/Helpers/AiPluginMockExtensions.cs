using Moq;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Tests.Helpers;

/// <summary>Hilfsmethoden zum Aufsetzen der Terminal-Spec-Rückgabe auf <see cref="Mock{T}"/>-Plugins.</summary>
internal static class AiPluginMockExtensions
{
    /// <summary>Konfiguriert <see cref="IAiPlugin.GetTerminalStartSpecAsync"/> des Mocks mit einer einfachen
    /// <see cref="TerminalSessionStartSpec"/> (FileName/Arguments), damit der interaktive Startpfad in Tests
    /// ohne echte Plugin-Implementierung läuft.</summary>
    /// <param name="pluginMock">Der Plugin-Mock.</param>
    /// <param name="fileName">Der zurückzugebende Executable-Name (Default: <c>cmd.exe</c>).</param>
    /// <param name="arguments">Die zurückzugebenden Argumente.</param>
    /// <returns>Der Mock für verkettete Aufrufe.</returns>
    internal static Mock<IAiPlugin> SetupTerminalSpec(this Mock<IAiPlugin> pluginMock, string fileName = "cmd.exe", string arguments = "")
    {
        pluginMock
            .Setup(p => p.GetTerminalStartSpecAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TerminalSessionStartSpec
            {
                FileName = fileName,
                Arguments = arguments,
                PluginName = "TestPlugin",
            });
        return pluginMock;
    }

    /// <summary>Konfiguriert den Mock für den ACP-Pfad: <see cref="IAiPlugin.TerminalCapabilities"/> enthält
    /// <see cref="TerminalProviderCapabilities.SupportsAcp"/>, <c>GetSettingGroups</c> liefert das
    /// <c>SessionMode</c>-Enum-Feld und <c>IAiPlugin.GetAcpSessionSpecAsync</c> eine einfache
    /// <see cref="AcpSessionSpec"/> (FileName/Arguments), damit die ACP-Modusauflösung und der
    /// ACP-Startpfad in Tests ohne echte Plugin-Implementierung laufen.</summary>
    /// <param name="pluginMock">Der Plugin-Mock.</param>
    /// <param name="fileName">Der zurückzugebende Executable-Name (Default: <c>acp-test-server</c>).</param>
    /// <param name="arguments">Die zurückzugebenden Argumente (Default: <c>acp</c>).</param>
    /// <param name="environmentVariables">Optionale Umgebungsvariablen der Spec.</param>
    /// <returns>Der Mock für verkettete Aufrufe.</returns>
    internal static Mock<IAiPlugin> SetupAcpSpec(this Mock<IAiPlugin> pluginMock, string fileName = "acp-test-server",
        string arguments = "acp", IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        pluginMock.SetupGet(p => p.TerminalCapabilities)
            .Returns(TerminalProviderCapabilities.SupportsPty | TerminalProviderCapabilities.SupportsAcp);
        pluginMock.Setup(p => p.GetSettingGroups())
            .Returns([new PluginSettingGroup("Session",
            [
                new PluginSettingField(
                    Key: "SessionMode",
                    Label: "Session-Modus",
                    FieldType: PluginSettingFieldType.Enum,
                    EnumOptions: ["Konsole", "ACP"],
                    DefaultValue: "Konsole")
            ])]);
        pluginMock
            .Setup(p => p.GetAcpSessionSpecAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((string directory, string? _, CancellationToken _) => Task.FromResult<AcpSessionSpec?>(new AcpSessionSpec
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = directory,
                EnvironmentVariables = environmentVariables ?? new Dictionary<string, string?>(),
                PluginName = "TestPlugin",
            }));
        return pluginMock;
    }
}
