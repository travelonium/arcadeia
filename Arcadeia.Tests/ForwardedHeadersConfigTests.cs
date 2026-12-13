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
using System.Net;
using Arcadeia;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace Arcadeia.Tests
{
    // The forwarded-header flags and the trusted proxies must land on the same options object the
    // middleware resolves from DI, or a configured proxy is silently ignored and the sign-in limiter
    // keys every request on the proxy's address (one shared bucket).
    public class ForwardedHeadersConfigTests
    {
        [Fact]
        public void SetsBothFlagsAndTheConfiguredProxyOnTheSameOptions()
        {
            var options = new ForwardedHeadersOptions();

            Startup.ConfigureForwardedHeaders(options, ["10.1.2.3", "::ffff:10.1.2.4"], null);

            Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
            Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedProto));
            Assert.Contains(IPAddress.Parse("10.1.2.3"), options.KnownProxies);
            Assert.Contains(IPAddress.Parse("::ffff:10.1.2.4"), options.KnownProxies);
        }

        [Fact]
        public void TrustsAConfiguredNetwork_SoAProxyWithoutAFixedAddressIsCovered()
        {
            var options = new ForwardedHeadersOptions();

            Startup.ConfigureForwardedHeaders(options, null, ["172.29.0.0/16"]);

            Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
            Assert.Contains(options.KnownIPNetworks, n => n.Contains(IPAddress.Parse("172.29.5.7")));
            Assert.DoesNotContain(options.KnownIPNetworks, n => n.Contains(IPAddress.Parse("10.0.0.1")));
        }

        [Fact]
        public void WithNothingConfigured_SetsTheFlagsAndAddsNoTrust()
        {
            var options = new ForwardedHeadersOptions();
            int proxies = options.KnownProxies.Count;
            int networks = options.KnownIPNetworks.Count;

            Startup.ConfigureForwardedHeaders(options, null, null);

            // The flags are still set on the DI options; trust stays at its fail-closed default.
            Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
            Assert.Equal(proxies, options.KnownProxies.Count);
            Assert.Equal(networks, options.KnownIPNetworks.Count);
        }
    }
}
