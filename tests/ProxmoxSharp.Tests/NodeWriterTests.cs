using System.Net;
using System.Text;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using ProxmoxSharp.Nodes;
using Xunit;

namespace ProxmoxSharp.Tests;

/// <summary>
/// Contract for <see cref="NodeWriter.WakeOnLanAsync"/>: POST /nodes/{node}/wakeonlan,
/// returns the envelope's <c>data</c> string (the MAC) or null when it is not a string,
/// and surfaces HTTP errors as InvalidOperationException carrying status and body.
/// </summary>
public class NodeWriterTests
{
    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static NodeWriter Writer(Handler handler) =>
        new(new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: new HttpClient(handler))
        {
            BaseUrl = "https://proxmox.test/api2/json",
        });

    [Fact]
    public void Constructor_throws_on_null_adapter() =>
        Assert.Throws<ArgumentNullException>(() => new NodeWriter(null!));

    [Fact]
    public async Task WakeOnLan_posts_to_nodes_node_wakeonlan_with_json_accept_and_no_body()
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":"18:c0:4d:de:9f:82"}""");

        await Writer(h).WakeOnLanAsync("desktop-01");

        var req = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("/api2/json/nodes/desktop-01/wakeonlan", req.RequestUri!.AbsolutePath.TrimEnd('/'));
        Assert.Contains(req.Headers.Accept, a => a.MediaType == "application/json");
        Assert.True(string.IsNullOrEmpty(Assert.Single(h.Bodies)));
    }

    [Fact]
    public async Task WakeOnLan_returns_mac_from_data()
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":"18:c0:4d:de:9f:82"}""");

        Assert.Equal("18:c0:4d:de:9f:82", await Writer(h).WakeOnLanAsync("desktop-01"));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"data":null}""")]
    [InlineData("""{"data":42}""")]
    [InlineData("""{"data":{"mac":"18:c0:4d:de:9f:82"}}""")]
    [InlineData("""{"data":["18:c0:4d:de:9f:82"]}""")]
    [InlineData("""{"data":true}""")]
    public async Task WakeOnLan_returns_null_when_data_is_absent_null_or_not_a_string(string json)
    {
        var h = new Handler(HttpStatusCode.OK, json);

        Assert.Null(await Writer(h).WakeOnLanAsync("desktop-01"));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, 500)]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    [InlineData(HttpStatusCode.BadRequest, 400)]
    [InlineData((HttpStatusCode)595, 595)]
    public async Task WakeOnLan_throws_with_status_code_and_proxmox_error_body(HttpStatusCode status, int code)
    {
        var h = new Handler(status, """{"data":null,"message":"no such node wake-marker","errors":{"node":"bad-node-marker"}}""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Writer(h).WakeOnLanAsync("desktop-01"));

        Assert.Contains(code.ToString(), ex.Message);
        Assert.Contains("no such node wake-marker", ex.Message);
        Assert.Contains("bad-node-marker", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task WakeOnLan_rejects_blank_node_before_any_request(string? node)
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":"x"}""");

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Writer(h).WakeOnLanAsync(node!));

        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task WakeOnLan_honours_a_cancelled_token()
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":"18:c0:4d:de:9f:82"}""");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Writer(h).WakeOnLanAsync("desktop-01", cts.Token));
    }
}
