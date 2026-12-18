using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Gemeinsame sicherheitsrelevante Primitive der plugin-spezifischen
/// Orchestrierungslayouts. Namens-, Pfad- und Berechtigungsregeln dürfen nicht in den
/// einzelnen Plugin-Factories auseinanderlaufen.</summary>
internal static partial class OrchestrationLayoutSecurity
{
    private static readonly Regex SafeNamePattern = SafeNameRegex();
    private static readonly Regex EnvironmentVariablePattern = EnvironmentVariableRegex();

    internal static void ValidateName(string value, string parameterName, string diagnosticContext)
    {
        if (!SafeNamePattern.IsMatch(value))
            throw new ArgumentException("Der Name darf nur sichere Zeichen ohne " + diagnosticContext + "-Sonderbedeutung enthalten.", parameterName);
    }

    internal static void ValidateTokenEnvironmentVariable(string tokenEnvironmentVariable, bool rejectCopilotControlKeys = false)
    {
        if (!EnvironmentVariablePattern.IsMatch(tokenEnvironmentVariable))
            throw new ArgumentException("Die Token-Umgebungsvariable hat keinen zulässigen Namen.", nameof(tokenEnvironmentVariable));
        if (IsolatedAcpProcessFactory.IsSystemWhitelistedKey(tokenEnvironmentVariable)
            || (rejectCopilotControlKeys
                && (tokenEnvironmentVariable.Equals("COPILOT_HOME", StringComparison.OrdinalIgnoreCase)
                    || tokenEnvironmentVariable.Equals("COPILOT_CACHE_HOME", StringComparison.OrdinalIgnoreCase)
                    || tokenEnvironmentVariable.Equals("COPILOT_AUTO_UPDATE", StringComparison.OrdinalIgnoreCase))))
        {
            throw new ArgumentException(rejectCopilotControlKeys
                ? "Die Token-Umgebungsvariable darf keinen System- oder Copilot-Steuerungsschlüssel überschreiben."
                : "Die Token-Umgebungsvariable hat keinen zulässigen isolierten Namen.", nameof(tokenEnvironmentVariable));
        }
    }

    internal static void ValidateLoopbackHttpUrl(string mcpServerUrl, string parameterName = "mcpServerUrl")
    {
        if (!Uri.TryCreate(mcpServerUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Die MCP-Server-URL muss eine absolute HTTP(S)-URL sein.", parameterName);
        if (!uri.IsLoopback)
            throw new ArgumentException("Die MCP-Server-URL muss auf den Loopback-Host zeigen.", parameterName);
    }

    internal static void EnsureOutsideGitRepository(string path)
    {
        var full = Path.GetFullPath(path);
        var current = new DirectoryInfo(full);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, ".git")) || File.Exists(Path.Combine(current.FullName, ".git")))
                throw new InvalidOperationException("Das Orchestrierungsverzeichnis '" + full + "' liegt innerhalb eines Git-Repositories.");
            current = current.Parent;
        }
    }

    internal static void CreatePrivateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            var identity = WindowsIdentity.GetCurrent().User ?? throw new UnauthorizedAccessException("Benutzeridentität unbekannt.");
            var security = new DirectorySecurity();
            security.SetOwner(identity);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex SafeNameRegex();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentVariableRegex();
}
