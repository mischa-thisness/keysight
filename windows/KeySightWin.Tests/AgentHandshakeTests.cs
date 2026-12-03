using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using KeySightWin.Services;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>
/// The token-free server handshake (GET /api/v1/handshake) and the stdio proxy's checks around it: the proxy
/// sends its token only to a listener that proves it already holds it, and never relays non-JSON-RPC bodies.
/// </summary>
public class AgentHandshakeTests
{
    private const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly string Nonce = string.Concat(Enumerable.Repeat("ab", 32));

    [Fact]
    public void HandshakeProof_MatchesThePythonServer()
    {
        // Same vector as mcp/keysight_mcp.py handshake_proof(token, 18430, "ab" * 32).
        Assert.Equal("b149e087c2c437b9be6d522b3bbe05549f9cc89f0118ab49f65f8be16800a0d1",
            KeySightAgentServer.HandshakeProof(Token, 18430, Nonce));
        Assert.NotEqual(KeySightAgentServer.HandshakeProof(Token, 18430, Nonce), KeySightAgentServer.HandshakeProof(Token, 18431, Nonce));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", false)]
    [InlineData("0123456789abcdef0123456789abcdeg", false)]
    public void IsValidHandshakeNonce(string? nonce, bool expected)
    {
        Assert.Equal(expected, KeySightAgentServer.IsValidHandshakeNonce(nonce));
        Assert.False(KeySightAgentServer.IsValidHandshakeNonce(new string('a', 129)));
    }

    [Fact]
    public void BuildHandshakeResponse_ProvesTheLocalTokenWithoutRevealingIt()
    {
        using var cfg = new TempConfigDir();
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        var (status, body) = KeySightAgentServer.BuildHandshakeResponse("GET", "nonce=" + Nonce, true, 18999);
        Assert.Equal(200, status);
        string text = Encoding.UTF8.GetString(body);
        Assert.DoesNotContain(tok, text);
        var proofs = JsonNode.Parse(text)!["proofs"]!.AsArray().Select(p => p!.GetValue<string>()).ToList();
        Assert.Contains(KeySightAgentServer.HandshakeProof(tok, 18999, Nonce), proofs);
        // Off-loopback the per-install token is not accepted, so no proof for it is given.
        var (_, remoteBody) = KeySightAgentServer.BuildHandshakeResponse("GET", "nonce=" + Nonce, false, 18999);
        Assert.Empty(JsonNode.Parse(remoteBody)!["proofs"]!.AsArray());
        Assert.Equal(400, KeySightAgentServer.BuildHandshakeResponse("GET", "nonce=xyz", true, 18999).Status);
        Assert.Equal(400, KeySightAgentServer.BuildHandshakeResponse("GET", "", true, 18999).Status);
        Assert.Equal(405, KeySightAgentServer.BuildHandshakeResponse("POST", "nonce=" + Nonce, true, 18999).Status);
    }

    /// <summary>A loopback listener that answers the handshake with proofs for the given tokens and records everything else.</summary>
    private sealed class FakeListener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public readonly List<string> OtherRequests = new();
        public int Port { get; }

        public FakeListener(params string[] tokens)
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _listener.AcceptTcpClientAsync(); } catch { return; }
                    using (c)
                    {
                        var s = c.GetStream();
                        var buf = new byte[8192];
                        int n = await s.ReadAsync(buf);
                        string head = Encoding.ASCII.GetString(buf, 0, n);
                        string first = head.Split("\r\n")[0];
                        string body;
                        if (first.StartsWith("GET /api/v1/handshake?nonce="))
                        {
                            string nonce = first["GET /api/v1/handshake?nonce=".Length..].Split(' ')[0];
                            var proofs = new JsonArray(tokens.Select(t => (JsonNode)KeySightAgentServer.HandshakeProof(t, Port, nonce)).ToArray());
                            body = new JsonObject { ["ok"] = true, ["proofs"] = proofs }.ToJsonString();
                        }
                        else
                        {
                            lock (OtherRequests) OtherRequests.Add(head);
                            body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}";
                        }
                        var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                        await s.WriteAsync(resp);
                    }
                }
            });
        }

        public void Dispose() => _listener.Stop();
    }

    [Fact]
    public void VerifyLiveServer_AcceptsOnlyAListenerThatHoldsTheToken()
    {
        using var real = new FakeListener(Token);
        Assert.True(KeySightAgentServer.VerifyLiveServer($"http://127.0.0.1:{real.Port}", Token, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));

        using var squatter = new FakeListener();
        Assert.False(KeySightAgentServer.VerifyLiveServer($"http://127.0.0.1:{squatter.Port}", Token, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));

        using var other = new FakeListener(new string('f', 64));
        Assert.False(KeySightAgentServer.VerifyLiveServer($"http://127.0.0.1:{other.Port}", Token, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));
        Assert.False(KeySightAgentServer.VerifyLiveServer($"http://127.0.0.1:{real.Port}", "", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));
        Assert.Empty(real.OtherRequests);
        Assert.Empty(squatter.OtherRequests);
    }

    [Fact]
    public void NormalizeLiveAnswer_WrapsAnythingThatIsNotJsonRpc()
    {
        string req = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\"}";
        string ok = "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}";
        Assert.Equal(ok, KeySightAgentServer.NormalizeLiveAnswer(req, 200, ok));

        var disabled = JsonNode.Parse(KeySightAgentServer.NormalizeLiveAnswer(req, 503, "{\"ok\":false,\"error\":\"agent_mcp_disabled\",\"hint\":\"Set it.\"}")!)!;
        Assert.Equal(7, disabled["id"]!.GetValue<int>());
        Assert.Equal(-32000, disabled["error"]!["code"]!.GetValue<int>());
        Assert.Contains("Set it.", disabled["error"]!["message"]!.GetValue<string>());

        var html = JsonNode.Parse(KeySightAgentServer.NormalizeLiveAnswer(req, 200, "<html>hi</html>")!)!;
        Assert.Equal(-32000, html["error"]!["code"]!.GetValue<int>());
        Assert.Null(KeySightAgentServer.NormalizeLiveAnswer("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/x\"}", 503, "{}"));
        Assert.Null(KeySightAgentServer.NormalizeLiveAnswer(req, 200, ""));
    }
}
