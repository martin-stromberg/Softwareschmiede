using Softwareschmiede.Application.Services;

namespace Softwareschmiede.TestSupport;

/// <summary>Testdouble des GitHub-App-Admin-Fachdienstes für die SCM-Test-Fixtures: Der
/// Einrichtungsstatus ist grundsätzlich nicht bestätigt (Server nicht erreichbar), sodass der
/// bisherige Inbox-/Pull-Abruf in den Fixtures unverändert aktiv bleibt — das entspricht der
/// konservativen Auslegung des Beobachtungsmodus ohne erreichbaren Status-Server.</summary>
internal sealed class FakeGitHubAppAdminService : IGitHubAppAdminService
{
    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
            GitHubAppAdminErrorKind.ServerUnavailable, "Testdouble: kein Status-Server erreichbar."));

    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>> GetMigrationDiagnosticsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Error(
            GitHubAppAdminErrorKind.ServerUnavailable, "Testdouble: kein Status-Server erreichbar."));

    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminSavedConnection>> SaveConnectionAsync(
        GitHubAppAdminConnectionInput input, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
