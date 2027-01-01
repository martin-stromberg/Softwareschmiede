using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Application.Services;

/// <summary>Verbindliche, gemeinsame Domänenabbildung eines Security-Alerts auf die
/// Issue-Anlagedaten. Der manuelle UI-Pfad (Alert konvertieren) und das interne MCP-Werkzeug
/// <c>start_security_issue_task</c> verwenden ausschließlich diese Abbildung, damit beide Wege
/// dieselbe Aufgaben-/Issue-Struktur erzeugen.</summary>
public static class AlertIssueCreateMapping
{
    /// <summary>Baut die Issue-Anfrage zum Alert — identisch für manuellen und MCP-Pfad.</summary>
    public static IssueCreateRequest BuildIssueCreateRequest(ScmAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var title = $"Code scanning alert: {alert.Title}";
        var location = alert.FilePath is null
            ? "-"
            : alert.StartLine is null ? alert.FilePath : $"{alert.FilePath}:{alert.StartLine}";
        var body = string.Join(Environment.NewLine, new[]
        {
            "Automatisch aus einem GitHub-Code-Scanning-Alert erstellt.",
            string.Empty,
            $"Alert-Typ: {alert.AlertType}",
            $"Severity: {alert.Severity ?? "-"}",
            $"Status: {alert.State ?? "-"}",
            $"Tool: {alert.ToolName ?? "-"}",
            $"Rule: {alert.RuleName ?? alert.RuleId ?? "-"}",
            $"Betroffener Ort: {location}",
            $"Alert-URL: {alert.AlertUrl ?? "-"}",
            string.Empty,
            alert.Description ?? "-"
        });

        return new IssueCreateRequest(title, body);
    }
}
