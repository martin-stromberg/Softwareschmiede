using FluentAssertions;
using Moq;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Unit-Tests des geführten GitHub-App-Einrichtungs-Wizards.</summary>
public sealed class GitHubAppSetupWizardViewModelTests
{
    private const string PemLookingPrivateKey = "-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----";

    /// <summary>Eine fehlende Remote-Status-Verbindung führt verständlich und sperrt den Eingabeschritt.</summary>
    [Fact]
    public async Task InitializeAsync_WithoutRemoteConnection_ShowsGuidanceAndBlocksInput()
    {
        var service = new Mock<IGitHubAppAdminService>();
        service.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                GitHubAppAdminErrorKind.MissingRemoteConnection,
                "Die Status-Webseite ist nicht aktiviert."));
        var sut = new GitHubAppSetupWizardViewModel(service.Object);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        sut.CanContinueToInput.Should().BeFalse();
        sut.ConnectionStatusText.Should().Contain("Status-Webseite");
        sut.ErrorMessage.Should().BeNull();
    }

    /// <summary>Ein leerer Serverbestand erlaubt den Eingabeschritt und erklärt den Ausgangszustand.</summary>
    [Fact]
    public async Task InitializeAsync_WithEmptyServerStatus_AllowsInput()
    {
        var service = new Mock<IGitHubAppAdminService>();
        service.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(0, 0, 0, false, [])));
        var sut = new GitHubAppSetupWizardViewModel(service.Object);

        await sut.InitializeAsync(TestContext.Current.CancellationToken);

        sut.CanContinueToInput.Should().BeTrue();
        sut.ConnectionStatusText.Should().Contain("noch keine GitHub-App");
    }

    /// <summary>Ungültige Eingaben werden verständlich im Wizard gemeldet und nicht an den Server übertragen.</summary>
    [Fact]
    public async Task SaveCommand_InvalidAppId_ShowsValidationErrorWithoutServerCall()
    {
        var service = new Mock<IGitHubAppAdminService>();
        var sut = new GitHubAppSetupWizardViewModel(service.Object);
        sut.AppName = "Meine App";
        sut.AppIdText = "abc";
        sut.PrivateKey = PemLookingPrivateKey;
        sut.WebhookSecret = "hook";

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("App-ID");
        service.Verify(
            s => s.SaveConnectionAsync(It.IsAny<GitHubAppAdminConnectionInput>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>Bei erfolgreicher Übertragung werden die Geheimnisse verworfen; der Wizard bleibt mit der Webhook-URL im Ergebnisschritt offen und schließt erst über „Fertig“.</summary>
    [Fact]
    public async Task SaveCommand_Success_ShowsWebhookUrlAndClosesOnlyAfterFinish()
    {
        var service = new Mock<IGitHubAppAdminService>();
        var saved = CreateSaved();
        service.Setup(s => s.SaveConnectionAsync(It.IsAny<GitHubAppAdminConnectionInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminSavedConnection>.Ok(saved));
        var sut = new GitHubAppSetupWizardViewModel(service.Object);
        var closeResults = new List<bool>();
        sut.CloseRequested += (_, result) => closeResults.Add(result);
        sut.AppName = " Meine App ";
        sut.AppIdText = "42";
        sut.PrivateKey = PemLookingPrivateKey;
        sut.WebhookSecret = " hook ";

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        service.Verify(
            s => s.SaveConnectionAsync(
                It.Is<GitHubAppAdminConnectionInput>(input =>
                    input.Name == "Meine App"
                    && input.AppId == 42
                    && input.PrivateKey == PemLookingPrivateKey
                    && input.WebhookSecret == "hook"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        sut.PrivateKey.Should().BeEmpty();
        sut.WebhookSecret.Should().BeEmpty();
        closeResults.Should().BeEmpty();
        sut.IsResultStep.Should().BeTrue();
        sut.IsEditingStep.Should().BeFalse();
        sut.WebhookUrl.Should().Be(saved.WebhookUrl.AbsoluteUri);

        sut.FinishCommand.Execute(null);

        closeResults.Should().Equal(true);
    }

    /// <summary>Eine API-Ablehnung bleibt als verständliche Fehlermeldung im Wizard statt technisch abzubrechen.</summary>
    [Fact]
    public async Task SaveCommand_ApiRejection_ShowsFriendlyErrorAndDoesNotClose()
    {
        var service = new Mock<IGitHubAppAdminService>();
        service.Setup(s => s.SaveConnectionAsync(It.IsAny<GitHubAppAdminConnectionInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminSavedConnection>.Error(
                GitHubAppAdminErrorKind.Validation,
                "Der Status-Server hat die eingegebenen Daten abgelehnt."));
        var sut = new GitHubAppSetupWizardViewModel(service.Object);
        var closeRequested = false;
        sut.CloseRequested += (_, _) => closeRequested = true;
        sut.AppName = "Meine App";
        sut.AppIdText = "42";
        sut.PrivateKey = PemLookingPrivateKey;
        sut.WebhookSecret = "hook";

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("abgelehnt");
        closeRequested.Should().BeFalse();
        sut.IsResultStep.Should().BeFalse();
    }

    private static GitHubAppAdminSavedConnection CreateSaved()
    {
        var id = new Guid("11111111-1111-1111-1111-111111111111");
        return new GitHubAppAdminSavedConnection(
            new GitHubAppAdminConnectionSummary(
                id,
                "Meine App",
                42,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                true,
                true,
                true),
            new Uri($"https://status.example.org/status/api/github-apps/{id:D}/webhook"));
    }
}
