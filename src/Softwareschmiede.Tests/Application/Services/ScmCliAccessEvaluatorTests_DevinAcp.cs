using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der ACP-spezifischen Devin-Startvertrag-Auswertung für den SCM-Antwortkanal.</summary>
public sealed class ScmCliAccessEvaluatorTests_DevinAcp
{
    /// <summary>Der im ACP-Handshake aktivierte Bypass-Modus gilt auch dann als Dateifreigabe,
    /// wenn das ursprüngliche Konsolen-Permission-Flag bewusst kein Prozessargument von devin acp ist.</summary>
    [Fact]
    public void EvaluateAcp_RequestedBypassWithoutProcessPermissionFlag_AllowsWorkspaceChannel()
    {
        var access = Evaluate("acp", "bypass");

        access.Status.Should().Be(ScmExchangeAccessStatus.Supported);
    }

    /// <summary>Ein nicht schreibfreigebender ACP-Modus bleibt auch ohne verworfene Konsolenflags sicher unbekannt.</summary>
    [Fact]
    public void EvaluateAcp_RequestedSmartWithoutProcessPermissionFlag_RemainsUnknown()
    {
        var access = Evaluate("acp", "smart");

        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
    }

    /// <summary>Der protokollseitig verifizierte Modus ist der aktuelle effektive Modus und überstimmt
    /// schwächere Umgebungsvorgaben, wie ein explizites Konsolenargument es im Terminalpfad täte.</summary>
    [Fact]
    public void EvaluateAcp_RequestedMode_OverridesEnvironmentMode()
    {
        var access = Evaluate("acp", "bypass", new Dictionary<string, string?>
        {
            ["DEVIN_PERMISSION_MODE"] = "auto",
        });

        access.Status.Should().Be(ScmExchangeAccessStatus.Supported);
    }

    /// <summary>Der Kanal-Fingerprint muss den effektiven ACP-Modus enthalten, damit unterschiedliche
    /// Berechtigungsstände bei sonst gleichem Start keine austauschbare Kanal-Challenge bilden.</summary>
    [Fact]
    public void EvaluateAcp_ConfigurationFingerprint_IncludesRequestedSessionMode()
    {
        var bypass = Evaluate("acp", "bypass");
        var smart = Evaluate("acp", "smart");

        bypass.ConfigurationFingerprint.Should().NotBe(smart.ConfigurationFingerprint);
    }

    private static ScmExchangeAccess Evaluate(string arguments, string? requestedSessionModeId,
        IReadOnlyDictionary<string, string?>? environmentVariables = null)
        => ScmCliAccessEvaluator.EvaluateAcp("Softwareschmiede.Devin", new AcpSessionSpec
        {
            FileName = "devin.exe",
            Arguments = arguments,
            WorkingDirectory = Path.GetFullPath(AppContext.BaseDirectory),
            EnvironmentVariables = environmentVariables ?? new Dictionary<string, string?>(),
            PluginName = "Devin CLI",
            RequestedSessionModeId = requestedSessionModeId,
        }, Guid.NewGuid(), []);
}
