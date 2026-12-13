using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using RestSharp;
using Sdkgen.Client.Authenticator;
using Sdkgen.Client.Credentials;
using Sdkgen.Client.Exception;
using Sdkgen.Client.Exception.Authenticator;
using Sdkgen.Client.TokenStore;

namespace Sdkgen.Client.Tests;

/// <summary>
/// The behaviour which is tested here is identical in all SDKgen client libraries
/// </summary>
public class ParityTest
{
    [Test]
    public void TestQuery()
    {
        RestRequest request = new("https://api.acme.com");
        new Parser("https://api.acme.com").Query(request, new Dictionary<string, object?>
        {
            { "float", 13.0 },
            { "list", new List<string> { "a", "b" } },
            { "empty", "" },
            { "missing", null },
        });

        var query = String.Join("&", request.Parameters.Select(parameter => parameter.Name + "=" + parameter.Value));

        Assert.That(query, Is.EqualTo("float=13&list=a,b&empty="));
    }

    [Test]
    public void TestRedirectUrlUsesConfiguredScopes()
    {
        var url = new OAuth2Authenticator(NewCredentials("https://api.acme.com")).BuildRedirectUrl("", null, null);

        Assert.That(url, Does.Contain("tenant=1&"));
        Assert.That(url, Does.Contain("scope=a").And.Contain("b"));
        Assert.That(url.Count(c => c == '?'), Is.EqualTo(1));
    }

    [Test]
    public async Task TestTokenWithoutLifetimeIsReused()
    {
        using Server server = new(200, "{\"access_token\":\"first\"}");
        RestClient client = new HttpClientFactory(new OAuth2Authenticator(NewCredentials(server.Url))).Factory();

        await client.ExecuteAsync(new RestRequest(server.Url + "/a"));
        await client.ExecuteAsync(new RestRequest(server.Url + "/b"));

        Assert.That(server.Requests.Count(request => request.StartsWith("POST /token")), Is.EqualTo(1));
    }

    [Test]
    public async Task TestTokenWhichExpiresSoonIsReplaced()
    {
        using Server server = new(200, "{\"access_token\":\"first\",\"expires_in\":60}", "{}", "{\"access_token\":\"second\",\"expires_in\":3600}", "{}");
        RestClient client = new HttpClientFactory(new OAuth2Authenticator(NewCredentials(server.Url))).Factory();

        await client.ExecuteAsync(new RestRequest(server.Url + "/a"));
        await client.ExecuteAsync(new RestRequest(server.Url + "/b"));

        Assert.That(server.Requests[3], Does.Contain("Bearer second"));
    }

    [Test]
    public void TestTokenError()
    {
        using Server server = new(500, "<html>");

        Assert.ThrowsAsync<InvalidAccessTokenException>(async () =>
            await new OAuth2Authenticator(NewCredentials(server.Url)).FetchAccessTokenByClientCredentials());
    }

    [Test]
    public async Task TestAcceptHeader()
    {
        using Server server = new(200, "{}");
        RestClient client = new HttpClientFactory(AuthenticatorFactory.Factory(new Anonymous())).Factory();

        await client.ExecuteAsync(new RestRequest(server.Url).AddHeader("Accept", "text/plain"));
        await client.ExecuteAsync(new RestRequest(server.Url));

        Assert.That(server.Requests[0], Does.Contain("Accept: text/plain\r\n"));
        Assert.That(server.Requests[0].Split("Accept:").Length, Is.EqualTo(2));
        Assert.That(server.Requests[1], Does.Contain("Accept: application/json\r\n"));
    }

    [Test]
    public void TestFileTokenStore()
    {
        var store = new FileTokenStore(null, "sdkgen_test_" + Guid.NewGuid());
        Assert.That(store.Get(), Is.Null);

        store.Persist(new AccessToken("first", "bearer", 60, null, null));
        Assert.That(store.Get()!.Token, Is.EqualTo("first"));

        store.Remove();
        Assert.That(store.Get(), Is.Null);
    }

    private static OAuth2 NewCredentials(string url)
    {
        return new OAuth2("id", "secret", url + "/token", url + "/auth?tenant=1", new MemoryTokenStore(), new List<string> { "a", "b" });
    }

    /// <summary>
    /// Answers with the given bodies and records all requests, the last body is repeated
    /// </summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public List<string> Requests { get; } = new();

        public string Url { get; }

        public Server(int status, params string[] bodies)
        {
            this._listener.Start();
            this.Url = "http://127.0.0.1:" + ((IPEndPoint) this._listener.LocalEndpoint).Port;

            new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        using var connection = this._listener.AcceptTcpClient();
                        var stream = connection.GetStream();
                        var buffer = new byte[65536];
                        var length = stream.Read(buffer, 0, buffer.Length);
                        this.Requests.Add(Encoding.UTF8.GetString(buffer, 0, length));

                        var body = bodies[Math.Min(this.Requests.Count, bodies.Length) - 1];
                        var response = $"HTTP/1.1 {status} OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
                        stream.Write(Encoding.UTF8.GetBytes(response));
                    }
                }
                catch (SocketException)
                {
                    // the listener was stopped
                }
            }) { IsBackground = true }.Start();
        }

        public void Dispose()
        {
            this._listener.Stop();
        }
    }
}
