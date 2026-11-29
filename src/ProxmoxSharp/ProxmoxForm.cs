using System.Text;
using System.Text.Json;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using ProxmoxSharp.Vm; // ProxmoxApiError (internal, same assembly)

namespace ProxmoxSharp;

/// <summary>
/// The raw form-send shared by the writers (<see cref="QemuWriter"/>, <see cref="Lxc.PctWriter"/>,
/// <see cref="Nodes.NodeWriter"/>). Hoisted out of QemuWriter/PctWriter when the third writer
/// appeared. Sends over the caller's Kiota adapter (same token-auth + TLS as the read client) and
/// returns Proxmox's <c>data</c> field when it is a string — a task UPID for lifecycle ops, a MAC
/// for wakeonlan — or <c>null</c> when the response carried none.
/// </summary>
internal static class ProxmoxForm
{
    // Catch-all error mapping: parse ANY error status into ProxmoxApiError, whose
    // IAdditionalDataHolder grabs every JSON field Proxmox returned (data/errors/message).
    private static readonly Dictionary<string, ParsableFactory<IParsable>> ErrorMapping = new()
    {
        ["4XX"] = static _ => new ProxmoxApiError(),
        ["5XX"] = static _ => new ProxmoxApiError(),
    };

    public static async Task<string?> SendAsync(
        IRequestAdapter adapter, Method method, string urlTemplate, Dictionary<string, object> pathParams,
        IReadOnlyDictionary<string, string>? form, CancellationToken ct)
    {
        var ri = new RequestInformation(method, urlTemplate, pathParams);
        ri.Headers.TryAdd("Accept", "application/json");
        if (form is not null)
        {
            var body = string.Join("&", form.Select(kv =>
                $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
            ri.SetStreamContent(new MemoryStream(Encoding.UTF8.GetBytes(body)), "application/x-www-form-urlencoded");
        }

        Stream? stream;
        try
        {
            stream = await adapter.SendPrimitiveAsync<Stream>(ri, ErrorMapping, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (ProxmoxApiError err)
        {
            // Surface Proxmox's actual error body — the generated client otherwise
            // throws a bare "no error factory for <code>" and discards the message.
            var detail = err.AdditionalData.Count > 0
                ? string.Join("; ", err.AdditionalData.Select(kv => $"{kv.Key}={Render(kv.Value)}"))
                : "(empty body)";
            throw new InvalidOperationException(
                $"Proxmox {method} {urlTemplate} failed (HTTP {err.ResponseStatusCode}): {detail}", err);
        }
        if (stream is null) return null;
        await using var _ = stream.ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString()
            : null;
    }

    // Kiota keeps a nested error field (Proxmox's per-parameter `errors` object) as an
    // UntypedNode, whose ToString() is only the type name. Render it so the detail survives.
    private static string Render(object? value) => value switch
    {
        null => "null",
        UntypedObject o => "{" + string.Join(", ", o.GetValue().Select(kv => $"{kv.Key}={Render(kv.Value)}")) + "}",
        UntypedArray a => "[" + string.Join(", ", a.GetValue().Select(Render)) + "]",
        UntypedNull => "null",
        UntypedString v => v.GetValue() ?? "null",
        UntypedBoolean v => v.GetValue() ? "true" : "false",
        UntypedInteger v => v.GetValue().ToString(System.Globalization.CultureInfo.InvariantCulture),
        UntypedLong v => v.GetValue().ToString(System.Globalization.CultureInfo.InvariantCulture),
        UntypedDouble v => v.GetValue().ToString(System.Globalization.CultureInfo.InvariantCulture),
        UntypedFloat v => v.GetValue().ToString(System.Globalization.CultureInfo.InvariantCulture),
        UntypedDecimal v => v.GetValue().ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
