/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */
using System.Net;
using System.Net.Sockets;
using System.Text;
using Arcadeia.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Arcadeia.Tests
{
    // The downloader goes through the egress proxy, so a URL that passed the up-front check still
    // can't reach the server's own network by redirecting there or by naming internal media. Here
    // ::1 stands for an internal address and 127.0.0.1 for a public one.
    public class EgressProxyTests : IAsyncLifetime
    {
        private readonly TcpListener _public = new(IPAddress.Loopback, 0);
        private readonly TcpListener _internal = new(IPAddress.IPv6Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private EgressProxy _proxy = null!;
        private int _internalHits;

        private int PublicPort => ((IPEndPoint)_public.LocalEndpoint).Port;
        private int InternalPort => ((IPEndPoint)_internal.LocalEndpoint).Port;

        private static Task<IPAddress[]> Resolve(string host, CancellationToken _) => Task.FromResult(host switch
        {
            "public.test" => new[] { IPAddress.Loopback },
            "internal.test" => [IPAddress.IPv6Loopback],
            "mixed.test" => [IPAddress.Loopback, IPAddress.IPv6Loopback],
            _ => throw new SocketException((int)SocketError.HostNotFound),
        });

        public async Task InitializeAsync()
        {
            _public.Start();
            _internal.Start();

            _ = Serve(_public, path => path == "/redirect"
                ? $"HTTP/1.1 302 Found\r\nLocation: http://internal.test:{InternalPort}/secret\r\nContent-Length: 0\r\n\r\n"
                : "HTTP/1.1 200 OK\r\nContent-Length: 6\r\nConnection: keep-alive\r\n\r\nPUBLIC");

            _ = Serve(_internal, _ =>
            {
                Interlocked.Increment(ref _internalHits);
                return "HTTP/1.1 200 OK\r\nContent-Length: 8\r\n\r\nINTERNAL";
            });

            _proxy = new EgressProxy(NullLogger<EgressProxy>.Instance, address => address.Equals(IPAddress.IPv6Loopback), Resolve);

            await _proxy.StartAsync(CancellationToken.None);
        }

        public async Task DisposeAsync()
        {
            await _proxy.StopAsync(CancellationToken.None);
            _proxy.Dispose();
            _stop.Cancel();
            _public.Stop();
            _internal.Stop();
        }

        private async Task Serve(TcpListener listener, Func<string, string> respond)
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;

                try { client = await listener.AcceptTcpClientAsync(_stop.Token); }
                catch { return; }

                _ = Task.Run(async () =>
                {
                    using var _ = client;
                    var stream = client.GetStream();
                    var buffer = new byte[8192];
                    var head = new StringBuilder();

                    while (!head.ToString().Contains("\r\n\r\n"))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0) return;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }

                    var path = head.ToString().Split(' ')[1];
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(respond(path)));
                });
            }
        }

        private HttpClient Client() => new(new HttpClientHandler
        {
            Proxy = new WebProxy(_proxy.Address),
            UseProxy = true,
            AllowAutoRedirect = true,
        });

        [Fact]
        public async Task APublicHost_IsReached_AndTheConnectionIsClosedAfter()
        {
            using var client = Client();

            var response = await client.GetAsync($"http://public.test:{PublicPort}/");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("PUBLIC", await response.Content.ReadAsStringAsync());
            Assert.True(response.Headers.ConnectionClose);
        }

        [Theory]
        [InlineData("internal.test")]
        [InlineData("mixed.test")]
        [InlineData("[::1]")]
        public async Task AnInternalHost_IsRefused(string host)
        {
            using var client = Client();

            var response = await client.GetAsync($"http://{host}:{InternalPort}/secret");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(0, _internalHits);
        }

        [Fact]
        public async Task ARedirectFromAPublicHostToAnInternalOne_IsRefusedAtTheSecondHop()
        {
            using var client = Client();

            var response = await client.GetAsync($"http://public.test:{PublicPort}/redirect");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(0, _internalHits);
        }

        private async Task<string> Connect(string authority, string? then = null)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _proxy.Address!.Port);
            var stream = client.GetStream();

            await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n\r\n"));

            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer);
            var answer = Encoding.ASCII.GetString(buffer, 0, read);

            if (then is null || !answer.StartsWith("HTTP/1.1 200")) return answer;

            await stream.WriteAsync(Encoding.ASCII.GetBytes(then));

            var through = new StringBuilder();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            while (!through.ToString().EndsWith("PUBLIC") && (read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                through.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }

            return through.ToString();
        }

        [Theory]
        [InlineData("internal.test")]
        [InlineData("[::1]")]
        public async Task ATunnelToAnInternalHost_IsRefused(string host)
        {
            var answer = await Connect($"{host}:{InternalPort}");

            Assert.StartsWith("HTTP/1.1 403", answer);
            Assert.Equal(0, _internalHits);
        }

        [Fact]
        public async Task ATunnelToAPublicHost_PassesTheBytesThrough()
        {
            var answer = await Connect($"public.test:{PublicPort}", "GET / HTTP/1.1\r\nHost: public.test\r\n\r\n");

            Assert.EndsWith("PUBLIC", answer);
        }

        [Fact]
        public async Task AnUnresolvableHost_IsABadGateway()
        {
            using var client = Client();

            var response = await client.GetAsync("http://nowhere.test/");

            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        }
    }
}
