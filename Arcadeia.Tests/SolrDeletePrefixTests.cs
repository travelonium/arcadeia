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
using Moq;
using SolrNet;
using System.Net.Http;
using Arcadeia.Solr;
using Arcadeia.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    // The prefix match that clears everything inside a folder must be its own whole-query delete: as
    // a whole query the path is the value verbatim, whereas embedded in a boolean (OR) query it ends
    // at the first space or bracket, so a folder whose path holds one is only partly or over cleared.
    public class SolrDeletePrefixTests
    {
        private static (SolrIndexService<Models.MediaContainer, ISolrOperations<Models.MediaContainer>> service, List<ISolrQuery> deletes) NewService()
        {
            var ops = new Mock<ISolrOperations<Models.MediaContainer>>();
            var deletes = new List<ISolrQuery>();

            ops.Setup(o => o.Delete(It.IsAny<ISolrQuery>()))
               .Callback<ISolrQuery>(deletes.Add)
               .Returns(new ResponseHeader());

            var service = new SolrIndexService<Models.MediaContainer, ISolrOperations<Models.MediaContainer>>(
                ops.Object,
                Mock.Of<IHttpClientFactory>(),
                Mock.Of<IOptionsMonitor<Settings>>(),
                NullLogger<SolrIndexService<Models.MediaContainer, ISolrOperations<Models.MediaContainer>>>.Instance,
                new SolrCore("core", "/solr/core"));

            return (service, deletes);
        }

        [Theory]
        [InlineData("/Media/Trip (2024)")]
        [InlineData("/Media/a^b")]
        [InlineData("/Media/a{b}c")]
        public void DeleteAt_IssuesTheInsideMatchAsAWholePrefixQueryWithTheRawPath(string path)
        {
            var (service, deletes) = NewService();

            Assert.True(service.DeleteAt(path));

            string expected = "{!prefix f=fullPath}" + path + "/";

            // The prefix match is a standalone SolrQuery carrying the raw path, not folded into an OR.
            var prefixQueries = deletes.OfType<SolrQuery>().Select(q => q.Query).ToList();
            Assert.Contains(expected, prefixQueries);

            // No standalone query both switches to the prefix parser and ORs clauses inline.
            Assert.DoesNotContain(prefixQueries, q => q.Contains("{!prefix") && q.Contains(" OR "));
        }

        [Theory]
        [InlineData("/Media/Trip (2024)")]
        [InlineData("/Media/a^b")]
        public void DeleteUnder_IssuesTheInsideMatchAsAWholePrefixQueryWithTheRawPath(string folder)
        {
            var (service, deletes) = NewService();

            Assert.True(service.DeleteUnder(folder));

            string expected = "{!prefix f=fullPath}" + folder + "/";

            var prefixQueries = deletes.OfType<SolrQuery>().Select(q => q.Query).ToList();
            Assert.Contains(expected, prefixQueries);
            Assert.DoesNotContain(prefixQueries, q => q.Contains("{!prefix") && q.Contains(" OR "));
        }
    }
}
