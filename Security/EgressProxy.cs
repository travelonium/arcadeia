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

namespace Arcadeia.Security
{
   /// <summary>
   /// A forward proxy on the loopback interface that the downloader is made to go through, so the
   /// address policy of <see cref="UrlGuard"/> holds for every connection it makes and not only for
   /// the URL it was first given: a redirect to an internal host, a page whose media URLs point
   /// inside the network, or a name that resolves differently by the time it's fetched (DNS
   /// rebinding) are all refused here. Each host is resolved once, every address it gets is checked,
   /// and the connection is made to the checked address itself, so nothing resolves it again after.
   ///
   /// It serves CONNECT (https, tunnelled as is) and absolute-form plain http requests. A plain http
   /// request is served alone on its connection, which is closed after the response, so a client that
   /// reuses the connection for another host can't have that request sent to the first.
   /// </summary>
   public sealed class EgressProxy : IHostedService, IDisposable
   {
      private const int MaxHead = 64 * 1024;

      private static readonly TimeSpan HeadTimeout = TimeSpan.FromSeconds(30);
      private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

      /// <summary>How long a connection may sit with nothing passing either way before it's closed.</summary>
      internal TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(2);

      private readonly ILogger<EgressProxy> _logger;
      private readonly Func<IPAddress, bool> _isBlocked;
      private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

      private TcpListener? _listener;
      private CancellationTokenSource? _stopping;
      private Task? _accepting;

      public EgressProxy(ILogger<EgressProxy> logger) : this(logger, UrlGuard.IsNonGlobal, Dns.GetHostAddressesAsync) { }

      /// <param name="isBlocked">Whether an address may not be connected to.</param>
      /// <param name="resolve">How a host name is resolved.</param>
      internal EgressProxy(ILogger<EgressProxy> logger, Func<IPAddress, bool> isBlocked, Func<string, CancellationToken, Task<IPAddress[]>> resolve)
      {
         _logger = logger;
         _isBlocked = isBlocked;
         _resolve = resolve;
      }

      /// <summary>The proxy's address, as a downloader is given it, or null while it isn't running.</summary>
      public Uri? Address { get; private set; }

      public Task StartAsync(CancellationToken cancellationToken)
      {
         _listener = new TcpListener(IPAddress.Loopback, 0);
         _listener.Start();

         var port = ((IPEndPoint)_listener.LocalEndpoint).Port;

         Address = new Uri($"http://127.0.0.1:{port}");
         _stopping = new CancellationTokenSource();
         _accepting = AcceptAsync(_listener, _stopping.Token);

         _logger.LogInformation("Egress Proxy Listening On: {}", Address);

         return Task.CompletedTask;
      }

      public async Task StopAsync(CancellationToken cancellationToken)
      {
         Address = null;

         _stopping?.Cancel();
         _listener?.Stop();

         if (_accepting is not null)
         {
            try { await _accepting.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (Exception) { /* stopping */ }
         }
      }

      public void Dispose()
      {
         _stopping?.Cancel();
         _listener?.Stop();
         _stopping?.Dispose();
      }

      private async Task AcceptAsync(TcpListener listener, CancellationToken cancellationToken)
      {
         while (!cancellationToken.IsCancellationRequested)
         {
            TcpClient client;

            try
            {
               client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
               return;
            }
            catch (SocketException e)
            {
               _logger.LogDebug("Egress Proxy Accept Failed: {}", e.Message);
               continue;
            }

            _ = Task.Run(() => ServeAsync(client, cancellationToken), CancellationToken.None);
         }
      }

      private async Task ServeAsync(TcpClient client, CancellationToken stopping)
      {
         using var _ = client;
         client.NoDelay = true;

         var downstream = client.GetStream();

         try
         {
            using var headTimeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            headTimeout.CancelAfter(HeadTimeout);

            var (head, rest) = await ReadHeadAsync(downstream, headTimeout.Token).ConfigureAwait(false);

            if (head is null)
            {
               await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
               return;
            }

            var lines = head.Split("\r\n");
            var requestLine = lines[0].Split(' ');

            if (requestLine.Length != 3)
            {
               await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
               return;
            }

            if (requestLine[0].Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
            {
               await TunnelAsync(downstream, requestLine[1], rest, stopping).ConfigureAwait(false);
            }
            else
            {
               await ForwardAsync(downstream, requestLine, lines[1..], rest, stopping).ConfigureAwait(false);
            }
         }
         catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
         {
            _logger.LogTrace("Egress Proxy Connection Ended: {}", e.Message);
         }
      }

      /// <summary>CONNECT host:port: a tunnel to a checked address, with the bytes passed as they are.</summary>
      private async Task TunnelAsync(NetworkStream downstream, string authority, byte[] rest, CancellationToken stopping)
      {
         if (!TrySplitAuthority(authority, out var host, out var port))
         {
            await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
            return;
         }

         using var upstream = await ConnectAsync(downstream, host, port, stopping).ConfigureAwait(false);

         if (upstream is null) return;

         await downstream.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), stopping).ConfigureAwait(false);

         var upstreamStream = upstream.GetStream();

         if (rest.Length > 0) await upstreamStream.WriteAsync(rest, stopping).ConfigureAwait(false);

         await SpliceAsync(downstream, upstreamStream, stopping).ConfigureAwait(false);
      }

      /// <summary>
      /// An absolute-form plain http request: it's sent to a checked address in origin form, with the
      /// connection to be closed after it, and the response is passed back saying so too.
      /// </summary>
      private async Task ForwardAsync(NetworkStream downstream, string[] requestLine, string[] headers, byte[] rest, CancellationToken stopping)
      {
         if (!Uri.TryCreate(requestLine[1], UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
         {
            await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
            return;
         }

         long length = 0;
         var forwarded = new StringBuilder();
         var hasHost = false;

         forwarded.Append(requestLine[0]).Append(' ').Append(uri.PathAndQuery).Append(' ').Append(requestLine[2]).Append("\r\n");

         foreach (var line in headers)
         {
            if (line.Length == 0) continue;

            var colon = line.IndexOf(':');

            if (colon <= 0)
            {
               await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
               return;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();

            if (IsHopByHop(name)) continue;

            if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
               // A chunked body would have to be parsed to know where the request ends; no client
               // the downloader uses sends one, so it's refused rather than passed along unbounded.
               await RespondAsync(downstream, 501, "Not Implemented", stopping).ConfigureAwait(false);
               return;
            }

            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) && (!long.TryParse(value, out length) || length < 0))
            {
               await RespondAsync(downstream, 400, "Bad Request", stopping).ConfigureAwait(false);
               return;
            }

            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) hasHost = true;

            forwarded.Append(name).Append(": ").Append(value).Append("\r\n");
         }

         if (!hasHost) forwarded.Append("Host: ").Append(uri.Authority).Append("\r\n");

         forwarded.Append("Connection: close\r\n\r\n");

         using var upstream = await ConnectAsync(downstream, uri.IdnHost, uri.Port, stopping).ConfigureAwait(false);

         if (upstream is null) return;

         var upstreamStream = upstream.GetStream();

         await upstreamStream.WriteAsync(Encoding.Latin1.GetBytes(forwarded.ToString()), stopping).ConfigureAwait(false);

         // The body, exactly as long as it's said to be, and nothing the client sends after it
         var body = (int)Math.Min(rest.Length, length);

         if (body > 0) await upstreamStream.WriteAsync(rest.AsMemory(0, body), stopping).ConfigureAwait(false);

         await CopyExactlyAsync(downstream, upstreamStream, length - body, stopping).ConfigureAwait(false);

         // The response head is told the connection closes, so the client doesn't reuse it
         using var headTimeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
         headTimeout.CancelAfter(IdleTimeout);

         var (responseHead, responseRest) = await ReadHeadAsync(upstreamStream, headTimeout.Token).ConfigureAwait(false);

         if (responseHead is null)
         {
            await RespondAsync(downstream, 502, "Bad Gateway", stopping).ConfigureAwait(false);
            return;
         }

         var response = new StringBuilder();

         foreach (var line in responseHead.Split("\r\n"))
         {
            if (line.Length == 0) continue;

            var colon = line.IndexOf(':');

            if (response.Length > 0 && colon > 0 && IsHopByHop(line[..colon].Trim())) continue;

            response.Append(line).Append("\r\n");
         }

         response.Append("Connection: close\r\n\r\n");

         await downstream.WriteAsync(Encoding.Latin1.GetBytes(response.ToString()), stopping).ConfigureAwait(false);

         if (responseRest.Length > 0) await downstream.WriteAsync(responseRest, stopping).ConfigureAwait(false);

         await CopyUntilIdleAsync(upstreamStream, downstream, stopping).ConfigureAwait(false);
      }

      private static bool IsHopByHop(string name) =>
         name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("TE", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Trailer", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase);

      /// <summary>
      /// Resolves the host, refuses it when any address it has isn't allowed, and connects to the
      /// checked addresses themselves. A refusal is answered on <paramref name="downstream"/>.
      /// </summary>
      private async Task<TcpClient?> ConnectAsync(NetworkStream downstream, string host, int port, CancellationToken stopping)
      {
         IPAddress[] addresses;

         if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
         {
            addresses = [literal];
         }
         else
         {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(UrlGuard.ResolveTimeout);

            try
            {
               addresses = await _resolve(host, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ArgumentException || (e is OperationCanceledException && !stopping.IsCancellationRequested))
            {
               await RespondAsync(downstream, 502, "Bad Gateway", stopping).ConfigureAwait(false);
               return null;
            }
         }

         if (addresses.Length == 0)
         {
            await RespondAsync(downstream, 502, "Bad Gateway", stopping).ConfigureAwait(false);
            return null;
         }

         if (addresses.Any(_isBlocked))
         {
            _logger.LogWarning("Egress Proxy Refused A Connection To: {}:{}", host, port);

            await RespondAsync(downstream, 403, "Forbidden", stopping).ConfigureAwait(false);
            return null;
         }

         foreach (var address in addresses)
         {
            var client = new TcpClient(address.AddressFamily) { NoDelay = true };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(ConnectTimeout);

            try
            {
               await client.ConnectAsync(address, port, timeout.Token).ConfigureAwait(false);

               return client;
            }
            catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !stopping.IsCancellationRequested))
            {
               client.Dispose();
            }
         }

         await RespondAsync(downstream, 502, "Bad Gateway", stopping).ConfigureAwait(false);

         return null;
      }

      private static bool TrySplitAuthority(string authority, out string host, out int port)
      {
         host = string.Empty;
         port = 0;

         var colon = authority.LastIndexOf(':');

         if (colon <= 0 || authority.EndsWith(']')) return false;

         host = authority[..colon];

         return int.TryParse(authority[(colon + 1)..], out port) && port is > 0 and < 65536 && host.Length > 0;
      }

      /// <summary>
      /// Reads up to the end of a message head. Gives the head (without its blank line) and whatever
      /// was read past it, or a null head when there's none within the limit.
      /// </summary>
      private static async Task<(string? Head, byte[] Remainder)> ReadHeadAsync(Stream stream, CancellationToken cancellationToken)
      {
         var buffer = new byte[MaxHead];
         var filled = 0;

         while (filled < buffer.Length)
         {
            var read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);

            if (read == 0) return (null, []);

            var from = Math.Max(0, filled - 3);
            filled += read;

            var end = buffer.AsSpan(from, filled - from).IndexOf("\r\n\r\n"u8);

            if (end >= 0)
            {
               end += from;

               return (Encoding.Latin1.GetString(buffer, 0, end), buffer[(end + 4)..filled]);
            }
         }

         return (null, []);
      }

      private static async Task RespondAsync(NetworkStream stream, int status, string reason, CancellationToken cancellationToken)
      {
         var response = $"HTTP/1.1 {status} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";

         try { await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken).ConfigureAwait(false); }
         catch (Exception e) when (e is IOException or SocketException) { /* the client is gone */ }
      }

      private async Task CopyExactlyAsync(Stream from, Stream to, long count, CancellationToken stopping)
      {
         var buffer = new byte[81920];

         while (count > 0)
         {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            idle.CancelAfter(IdleTimeout);

            var read = await from.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), idle.Token).ConfigureAwait(false);

            if (read == 0) return;

            await to.WriteAsync(buffer.AsMemory(0, read), stopping).ConfigureAwait(false);

            count -= read;
         }
      }

      /// <summary>Copies until the source ends or nothing comes from it for the idle time-out.</summary>
      private async Task CopyUntilIdleAsync(Stream from, Stream to, CancellationToken stopping)
      {
         var buffer = new byte[81920];

         while (true)
         {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            idle.CancelAfter(IdleTimeout);

            int read;

            try
            {
               read = await from.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
            {
               return;
            }

            if (read == 0) return;

            await to.WriteAsync(buffer.AsMemory(0, read), stopping).ConfigureAwait(false);
         }
      }

      /// <summary>Passes bytes both ways until either side ends, or neither sends for the idle time-out.</summary>
      private async Task SpliceAsync(NetworkStream a, NetworkStream b, CancellationToken stopping)
      {
         using var done = CancellationTokenSource.CreateLinkedTokenSource(stopping);

         // A tunnel can be quiet one way for long (a download only flows one way), so it's idle only
         // when neither way has moved for the time-out.
         var last = Environment.TickCount64;

         void Touch() => Interlocked.Exchange(ref last, Environment.TickCount64);

         async Task Pump(NetworkStream from, NetworkStream to)
         {
            var buffer = new byte[81920];

            try
            {
               while (true)
               {
                  var read = await from.ReadAsync(buffer, done.Token).ConfigureAwait(false);

                  if (read == 0) break;

                  Touch();

                  await to.WriteAsync(buffer.AsMemory(0, read), done.Token).ConfigureAwait(false);
               }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            finally
            {
               done.Cancel();
            }
         }

         async Task Watch()
         {
            try
            {
               while (!done.IsCancellationRequested)
               {
                  await Task.Delay(TimeSpan.FromSeconds(1), done.Token).ConfigureAwait(false);

                  if (Environment.TickCount64 - Interlocked.Read(ref last) > IdleTimeout.TotalMilliseconds) done.Cancel();
               }
            }
            catch (OperationCanceledException) { }
         }

         await Task.WhenAll(Pump(a, b), Pump(b, a), Watch()).ConfigureAwait(false);
      }
   }
}
