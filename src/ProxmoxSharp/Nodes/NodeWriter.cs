using Microsoft.Kiota.Abstractions;

namespace ProxmoxSharp.Nodes;

/// <summary>
/// Node-level write path. Today this is wake-on-LAN only (POST /nodes/{node}/wakeonlan).
/// <para>
/// The Proxmox method has no <c>proxyto</c>: the node the request is SENT TO builds and
/// broadcasts the magic packet, using the MAC from the target's
/// <c>/etc/pve/nodes/{node}/config</c> (<c>wakeonlan: …</c>) and its own broadcast/bind
/// settings. So the adapter's base URL picks the sender and <paramref name="node"/> picks the
/// target; a node refuses to wake itself. Needs <c>Sys.PowerMgmt</c> on <c>/nodes/{node}</c>.
/// </para>
/// </summary>
public sealed class NodeWriter
{
    private readonly IRequestAdapter _adapter;

    public NodeWriter(IRequestAdapter adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        _adapter = adapter;
    }

    /// <summary>Build a writer with the same auth/TLS wiring as <see cref="ProxmoxApi.Create"/>.</summary>
    public static NodeWriter Create(ProxmoxClientOptions options) => new(ProxmoxApi.CreateAdapter(options));

    private string BaseUrl => _adapter.BaseUrl ?? throw new InvalidOperationException("Adapter has no BaseUrl.");

    /// <summary>
    /// Ask the node behind this writer's base URL to send a wake-on-LAN packet to
    /// <paramref name="node"/> (POST /nodes/{node}/wakeonlan). Returns the MAC address Proxmox
    /// built the packet for, or <c>null</c> if the response carried no MAC. A sent packet is no
    /// proof the node wakes; poll the node's state for that. Throws
    /// <see cref="InvalidOperationException"/> with Proxmox's error text on an HTTP error
    /// (no <c>wakeonlan</c> MAC configured, target is the local node, missing privilege).
    /// </summary>
    public Task<string?> WakeOnLanAsync(string node, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(node);
        return ProxmoxForm.SendAsync(_adapter, Method.POST, "{+baseurl}/nodes/{node}/wakeonlan",
            new Dictionary<string, object> { ["baseurl"] = BaseUrl, ["node"] = node }, form: null, ct);
    }
}
