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

namespace Arcadeia.Security
{
   /// <summary>
   /// Keeps a download URL a user gives from pointing the server at its own network. Only http and
   /// https are allowed, and a host that is, or resolves to, a loopback, private, link-local,
   /// unique-local, carrier-grade-NAT, multicast or otherwise non-global address is refused, so a
   /// signed-in user can't make the download run reach internal services such as the unauthenticated
   /// Solr, the loopback interface or a cloud metadata endpoint.
   ///
   /// This is the up-front check, which refuses a URL that is plainly internal with a message the
   /// caller can read. What the URL leads to once fetched (a redirect, a page's media URLs, a name
   /// that resolves differently by then) is caught by <see cref="EgressProxy"/>, which the downloader
   /// is made to go through and which applies the same address policy to every connection it makes.
   /// </summary>
   public static class UrlGuard
   {
      /// <summary>
      /// Whether <paramref name="url"/> is safe to hand to the downloader. When it isn't,
      /// <paramref name="reason"/> says why, in words fit to show the caller.
      /// </summary>
      /// <param name="url">The URL the caller asked to download.</param>
      /// <param name="allowPrivateNetworkTargets">
      /// When true, the address checks are skipped, for a deployment that downloads from its own
      /// network on purpose. The scheme check still applies.
      /// </param>
      /// <param name="reason">Why the URL is refused, or an empty string when it is allowed.</param>
      public static bool IsAllowed(string? url, bool allowPrivateNetworkTargets, out string reason)
      {
         (var allowed, reason) = CheckAsync(url, allowPrivateNetworkTargets).GetAwaiter().GetResult();

         return allowed;
      }

      /// <summary>How long a host is given to resolve before the URL is refused.</summary>
      internal static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(5);

      /// <summary>
      /// The asynchronous form of <see cref="IsAllowed"/>: the host is resolved without holding a
      /// thread, and for at most <see cref="ResolveTimeout"/>, so a name whose nameserver doesn't
      /// answer can't tie up the thread pool.
      /// </summary>
      public static async Task<(bool Allowed, string Reason)> CheckAsync(string? url, bool allowPrivateNetworkTargets, CancellationToken cancellationToken = default)
      {
         if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
         {
            return (false, "The URL isn't valid.");
         }

         if ((uri.Scheme != Uri.UriSchemeHttp) && (uri.Scheme != Uri.UriSchemeHttps))
         {
            return (false, "Only http and https URLs are allowed.");
         }

         if (allowPrivateNetworkTargets) return (true, string.Empty);

         IPAddress[] addresses;

         if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var literal))
         {
            addresses = [literal];
         }
         else
         {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ResolveTimeout);

            try
            {
               addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
               // Whether it would have resolved to an internal address isn't known, so it's refused
               return (false, "The URL's host couldn't be resolved in time.");
            }
            catch (Exception e) when (e is SocketException or ArgumentException)
            {
               // A host that doesn't resolve reaches nothing internal; leave it to the downloader.
               return (true, string.Empty);
            }

            // Likewise, nothing to reach: let the downloader report the unresolvable host.
            if (addresses.Length == 0) return (true, string.Empty);
         }

         foreach (var address in addresses)
         {
            if (IsNonGlobal(address))
            {
               return (false, "The URL points at an address on the server's own network, which isn't allowed.");
            }
         }

         return (true, string.Empty);
      }

      /// <summary>Whether an address is anything other than a routable, global one.</summary>
      internal static bool IsNonGlobal(IPAddress address)
      {
         if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

         if (IPAddress.IsLoopback(address)) return true;
         if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return true;

         if (address.AddressFamily == AddressFamily.InterNetwork)
         {
            byte[] b = address.GetAddressBytes();

            if (b[0] == 0) return true;                           // 0.0.0.0/8 "this network"
            if (b[0] == 10) return true;                          // 10.0.0.0/8 private
            if (b[0] == 172 && (b[1] & 0xF0) == 0x10) return true; // 172.16.0.0/12 private
            if (b[0] == 192 && b[1] == 168) return true;          // 192.168.0.0/16 private
            if (b[0] == 169 && b[1] == 254) return true;          // 169.254.0.0/16 link-local, incl. metadata
            if (b[0] == 100 && (b[1] & 0xC0) == 0x40) return true; // 100.64.0.0/10 carrier-grade NAT
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return true; // 192.0.0.0/24 protocol assignments
            if (b[0] == 198 && (b[1] & 0xFE) == 18) return true;  // 198.18.0.0/15 benchmarking
            if (b[0] >= 224) return true;                         // 224.0.0.0/4 multicast and 240.0.0.0/4 reserved

            return false;
         }

         if (address.AddressFamily == AddressFamily.InterNetworkV6)
         {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal) return true;

            byte[] b = address.GetAddressBytes();

            // Forms that carry an IPv4 address, which is checked as such: NAT64 64:ff9b::/96,
            // 6to4 2002::/16 and the deprecated IPv4-compatible ::/96.
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b.Skip(4).Take(8).All(x => x == 0))
            {
               return IsNonGlobal(new IPAddress(b[12..16]));
            }

            if (b[0] == 0x20 && b[1] == 0x02) return IsNonGlobal(new IPAddress(b[2..6]));

            if (b.Take(12).All(x => x == 0)) return IsNonGlobal(new IPAddress(b[12..16]));

            return false;
         }

         return true; // an address of a family we don't expect is refused rather than trusted
      }
   }
}
