using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Fokussierte Unit-Tests der internen reinen fail-closed Antwortvalidierung
/// <see cref="DevinOrchestrationCertifier.TryValidateHostWireProbeToolListResponse"/>:
/// vollständige JSON-RPC-2.0-Hülle mit exakt korrespondierender Proben-id, kein error-Feld,
/// result-Objekt mit tools-Array und ausschließlich Objekteinträge mit nicht-leerem String-name.
/// Jede Abweichung ist ein geheimnisfreier Wire-Probenfehler — malformed Einträge werden niemals
/// still übersprungen.</summary>
public sealed class DevinOrchestrationCertifierTests_HostWireProbeValidation
{
    /// <summary>Positivfall: Eine hüllenkonforme Antwort mit exakt korrespondierender id und
    /// wohlgeformten Werkzeugeinträgen liefert die vollständige Namensmenge ohne Fehler.</summary>
    [Fact]
    public void TryValidateHostWireProbeToolListResponse_ConformantResponse_ReturnsAllToolNames()
    {
        const string payload = "{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":["
            + "{\"name\":\"list_project_events\",\"description\":\"d\",\"inputSchema\":{}},"
            + "{\"name\":\"get_project_state\"}]}}";

        var valid = DevinOrchestrationCertifier.TryValidateHostWireProbeToolListResponse(payload, out var names, out var error);

        valid.Should().BeTrue();
        error.Should().BeNull();
        names.Should().Equal("list_project_events", "get_project_state");
    }

    /// <summary>Fail-closed: Eine leere tools-Liste ist eine wohlgeformte, leere Namensmenge —
    /// die Mengenkonformität ist nicht Aufgabe der Hüllenvalidierung.</summary>
    [Fact]
    public void TryValidateHostWireProbeToolListResponse_EmptyToolsArray_ReturnsEmptyNames()
    {
        const string payload = "{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":[]}}";

        var valid = DevinOrchestrationCertifier.TryValidateHostWireProbeToolListResponse(payload, out var names, out var error);

        valid.Should().BeTrue();
        error.Should().BeNull();
        names.Should().BeEmpty();
    }

    /// <summary>Fail-closed Hüllenprüfung: Fehlende oder falsche jsonrpc-2.0-Kennung,
    /// fehlende/falsche korrespondierende id, vorhandenes error-Feld, fehlendes result-Objekt
    /// oder fehlendes tools-Array sind jeweils eigenständige Wire-Probenfehler.</summary>
    [Theory]
    [InlineData("{\"id\":\"certifier-host-probe\",\"result\":{\"tools\":[]}}", "fehlende jsonrpc-Kennung")]
    [InlineData("{\"jsonrpc\":\"1.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":[]}}", "falsche jsonrpc-Version")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"result\":{\"tools\":[]}}", "fehlende id")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"other-id\",\"result\":{\"tools\":[]}}", "nicht korrespondierende id")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"tools\":[]}}", "numerische statt String-id")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":[]},\"error\":{\"code\":-32601}}", "error-Feld trotz result")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\"}", "fehlendes result")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":[]}", "result ist kein Objekt")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{}}", "fehlendes tools-Array")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":{}}}", "tools ist kein Array")]
    [InlineData("[1,2,3]", "Antwortwurzel ist kein Objekt")]
    [InlineData("not json at all", "unparsebares JSON")]
    public void TryValidateHostWireProbeToolListResponse_EnvelopeViolations_FailClosed(string payload, string scenario)
    {
        var valid = DevinOrchestrationCertifier.TryValidateHostWireProbeToolListResponse(payload, out var names, out var error);

        valid.Should().BeFalse("die Hüllenabweichung '{0}' ist ein fail-closed Wire-Probenfehler", scenario);
        names.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace("der Wire-Probenfehler ist verständlich und geheimnisfrei");
    }

    /// <summary>Zentraler Regressionstest der fail-closed Evidence: Eine Antwort mit allen
    /// erwarteten gültigen Namen plus einem zusätzlichen malformed Eintrag darf niemals als
    /// deserialisierte Vertragsmenge durchgehen — der malformed Eintrag ist ein Wire-Probenfehler
    /// statt still übersprungen zu werden.</summary>
    [Theory]
    [InlineData("42", "Zahl statt Objekt")]
    [InlineData("{\"description\":\"ohne Namen\"}", "Objekt ohne name-Eigenschaft")]
    [InlineData("{\"name\":\"\"}", "leerer String-name")]
    [InlineData("{\"name\":\"   \"}", "blanker String-name")]
    [InlineData("{\"name\":42}", "numerischer name")]
    public void TryValidateHostWireProbeToolListResponse_MalformedToolEntryAmongValidNames_FailsClosed(string malformedEntry, string scenario)
    {
        var payload = "{\"jsonrpc\":\"2.0\",\"id\":\"certifier-host-probe\",\"result\":{\"tools\":["
            + "{\"name\":\"list_project_events\"},"
            + malformedEntry
            + "]}}";

        var valid = DevinOrchestrationCertifier.TryValidateHostWireProbeToolListResponse(payload, out var names, out var error);

        valid.Should().BeFalse("der malformed Eintrag '{0}' darf trotz gültiger übriger Namen niemals still übersprungen werden", scenario);
        names.Should().BeNull();
        error.Should().Contain("malformed", "der geheimnisfreie Fehlertext benennt die malformed Werkzeugliste");
    }
}
