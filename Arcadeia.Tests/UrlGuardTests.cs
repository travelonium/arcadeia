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

using Xunit;
using Arcadeia.Security;

namespace Arcadeia.Tests
{
    public class UrlGuardTests
    {
        // Literal IPs only, so the tests never touch DNS or the network.

        [Theory]
        [InlineData("http://1.2.3.4/clip.mp4")]
        [InlineData("https://1.2.3.4/clip.mp4")]
        [InlineData("http://[2606:4700:4700::1111]/clip.mp4")]
        [InlineData("https://8.8.8.8:8443/v.mp4")]
        public void AGlobalHttpUrl_IsAllowed(string url)
        {
            Assert.True(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out var reason));
            Assert.Empty(reason);
        }

        [Theory]
        [InlineData("file:///etc/passwd")]
        [InlineData("ftp://1.2.3.4/x")]
        [InlineData("gopher://1.2.3.4/x")]
        [InlineData("dict://1.2.3.4/x")]
        public void ASchemeOtherThanHttp_IsRefused(string url)
        {
            Assert.False(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out var reason));
            Assert.Equal("Only http and https URLs are allowed.", reason);
        }

        [Theory]
        [InlineData("http://127.0.0.1/x")]        // loopback
        [InlineData("http://127.0.0.1:8983/solr")] // the demonstrated Solr target
        [InlineData("http://[::1]/x")]             // IPv6 loopback
        [InlineData("http://10.0.0.5/x")]          // 10/8 private
        [InlineData("http://172.16.9.9/x")]        // 172.16/12 private
        [InlineData("http://172.31.255.1/x")]      // 172.16/12 private, top of range
        [InlineData("http://192.168.1.1/x")]       // 192.168/16 private
        [InlineData("http://169.254.169.254/latest/meta-data")] // link-local metadata
        [InlineData("http://100.64.0.1/x")]        // carrier-grade NAT
        [InlineData("http://0.0.0.0/x")]           // unspecified
        [InlineData("http://[fc00::1]/x")]         // unique-local IPv6
        [InlineData("http://[fe80::1]/x")]         // link-local IPv6
        [InlineData("http://239.0.0.1/x")]         // multicast
        public void AnAddressOnTheServersNetwork_IsRefused(string url)
        {
            Assert.False(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out var reason));
            Assert.Equal("The URL points at an address on the server's own network, which isn't allowed.", reason);
        }

        [Theory]
        [InlineData("http://172.15.0.1/x")]  // just below 172.16/12
        [InlineData("http://172.32.0.1/x")]  // just above 172.16/12
        [InlineData("http://192.167.0.1/x")] // not 192.168
        [InlineData("http://100.63.0.1/x")]  // just below 100.64/10
        [InlineData("http://100.128.0.1/x")] // just above 100.64/10
        public void AGlobalAddressNearAPrivateRange_IsAllowed(string url)
        {
            Assert.True(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out _));
        }

        [Theory]
        [InlineData("http://127.0.0.1:8983/solr")]
        [InlineData("http://10.0.0.5/x")]
        public void APrivateAddress_IsAllowedWhenPrivateTargetsAreEnabled(string url)
        {
            Assert.True(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: true, out var reason));
            Assert.Empty(reason);
        }

        [Fact]
        public void APrivateTargetWithANonHttpScheme_IsStillRefused()
        {
            // The scheme check applies even when private targets are allowed.
            Assert.False(UrlGuard.IsAllowed("file:///etc/passwd", allowPrivateNetworkTargets: true, out var reason));
            Assert.Equal("Only http and https URLs are allowed.", reason);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not a url")]
        public void AnUnparseableUrl_IsRefused(string? url)
        {
            Assert.False(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out var reason));
            Assert.Equal("The URL isn't valid.", reason);
        }

        [Theory]
        [InlineData("/relative/path")]
        [InlineData("//1.2.3.4/x")]
        public void AUrlThatIsNotAbsoluteHttp_IsRefused(string url)
        {
            // However it parses, a value that is not an absolute http(s) URL is never allowed.
            Assert.False(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out _));
        }

        [Theory]
        [InlineData("http://0.1.2.3/")]
        [InlineData("http://192.0.0.8/")]
        [InlineData("http://198.18.0.1/")]
        [InlineData("http://198.19.255.1/")]
        [InlineData("http://[64:ff9b::a9fe:a9fe]/")]   // NAT64 of 169.254.169.254
        [InlineData("http://[2002:a00:1::]/")]          // 6to4 of 10.0.0.1
        [InlineData("http://[::7f00:1]/")]              // IPv4-compatible 127.0.0.1
        public void ANonGlobalRangeOrAnEmbeddedOne_IsRefused(string url)
        {
            Assert.False(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out _));
        }

        [Theory]
        [InlineData("http://[64:ff9b::808:808]/")]      // NAT64 of 8.8.8.8
        [InlineData("http://[2002:808:808::]/")]        // 6to4 of 8.8.8.8
        public void AnEmbeddedGlobalAddress_IsAllowed(string url)
        {
            Assert.True(UrlGuard.IsAllowed(url, allowPrivateNetworkTargets: false, out _));
        }
    }
}
