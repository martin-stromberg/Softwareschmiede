using System.Text.Json;
using Softwareschmiede.Infrastructure.Acp.Protocol;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary>Normalisierte interne Sicht auf eine <c>session/request_permission</c>-Anfrage.</summary>
/// <param name="SessionId">Optionale ACP-Session-ID aus den Requestparametern.</param>
/// <param name="ToolCallId">Optionale Tool-Call-ID des Kontexts.</param>
/// <param name="Title">Optionaler Anzeigetitel des Kontexts.</param>
/// <param name="Options">Vom Agenten angebotene, normalisierte Optionen.</param>
internal sealed record AcpPermissionRequestDetails(
    string? SessionId,
    string? ToolCallId,
    string? Title,
    IReadOnlyList<AcpPermissionOption> Options);

/// <summary>Gemeinsame Auswahlregeln für hostseitig beantwortete ACP-Berechtigungsanfragen.
/// Die Regeln nutzen ausschließlich die maschinellen Vertragsfelder <c>kind</c> und <c>optionId</c>;
/// lokalisierte Anzeigenamen sind keine zulässige Entscheidungsgrundlage.</summary>
internal static class AcpPermissionRequestPolicy
{
    /// <summary>Normalisiert die Protokollparameter einer Berechtigungsanfrage tolerant gegenüber
    /// den im ACP-Vertrag zugelassenen Feldvarianten.</summary>
    internal static AcpPermissionRequestDetails Parse(JsonElement parameters)
    {
        AcpProtocol.TryDeserialize<AcpRequestPermissionRequest>(parameters, out var request);
        var options = (request?.Options ?? [])
            .Where(option => !string.IsNullOrWhiteSpace(option.EffectiveId))
            .Select(option => new AcpPermissionOption(
                option.EffectiveId!,
                option.EffectiveName ?? option.EffectiveId!,
                option.Kind))
            .ToArray();

        return new AcpPermissionRequestDetails(
            AcpProtocol.GetString(parameters, "sessionId"),
            request?.ToolCall?.EffectiveToolCallId,
            request?.ToolCall?.EffectiveTitle,
            options);
    }

    /// <summary>Wählt die beste passende Gewähren-Option. <c>allow_once</c> hat Vorrang, weil sie
    /// keine dauerhafte Privilegierung erzeugt und die hostseitige Beantwortung ohnehin jeden Request
    /// einzeln wiederholt. Danach gilt die Reihenfolge weiterer erkennbarer Allow-Optionen des Agenten.</summary>
    internal static AcpPermissionOption? SelectBestAllowOption(IEnumerable<AcpPermissionOption> options)
    {
        AcpPermissionOption? firstOtherAllowOption = null;
        foreach (var option in options)
        {
            if (!IsAllowOption(option))
                continue;
            if (IsAllowOnce(option))
                return option;
            firstOtherAllowOption ??= option;
        }

        return firstOtherAllowOption;
    }

    private static bool IsAllowOption(AcpPermissionOption option)
        => IsAllowValue(option.Kind) || IsAllowValue(option.OptionId);

    private static bool IsAllowValue(string? value)
        => value?.StartsWith("allow", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsAllowOnce(AcpPermissionOption option)
        => IsAllowOnceValue(option.Kind) || IsAllowOnceValue(option.OptionId);

    private static bool IsAllowOnceValue(string? value)
        => string.Equals(value, "allow_once", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "allowOnce", StringComparison.OrdinalIgnoreCase);
}
