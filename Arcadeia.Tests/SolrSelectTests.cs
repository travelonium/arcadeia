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
using Arcadeia.Solr;

namespace Arcadeia.Tests
{
    public class SolrSelectTests
    {
        private static List<KeyValuePair<string, string>>? Build(out string? error, params (string, string)[] input)
        {
            return SolrSelect.Build(input.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)), out error);
        }

        [Fact]
        public void TheLookUpOfAFileByItsFullPath_IsPassedOn()
        {
            // as the upload zone finds a file upload lost with the page
            var output = Build(out var error,
                ("q", "*:*"),
                ("fq", "{!term f=fullPath}/photos/a clip (1).mp4"),
                ("fq", "-flags:Deleted"),
                ("fl", "id,name,path,fullPath,dateModified"),
                ("rows", "1"));

            Assert.Null(error);
            Assert.NotNull(output);
            Assert.Contains(new KeyValuePair<string, string>("fq", "{!term f=fullPath}/photos/a clip (1).mp4"), output!);
        }

        [Fact]
        public void TheSearchOfTheLibrary_IsPassedOn()
        {
            var output = Build(out var error,
                ("q", "holiday"),
                ("fq", "-flags:Deleted"),
                ("fq", "{!terms f=checksum}a,b,c"),
                ("fq", "{!frange l=0 u=720 incu=false}min(def(width,0),def(height,0))"),
                ("fl", "id,name,children:[subquery],duplicates:[subquery]"),
                ("q.op", "AND"),
                ("defType", "edismax"),
                ("qf", "name_ngram^20"),
                ("sort", "name asc"),
                ("rows", "10000"),
                ("start", "0"),
                ("json.facet", "{\"checksums\":{\"type\":\"terms\",\"field\":\"checksum\"}}"),
                ("children.q", "{!field f=parents v=$row.id}"),
                ("children.fq", "-type:Folder"),
                ("duplicates.q", "{!term f=checksum v=$row.checksum}"),
                ("duplicates.fq", "-id:{!term f=id v=$row.id}"),
                ("duplicates.rows", "0"));

            Assert.Null(error);
            Assert.NotNull(output);
            Assert.Contains(output, x => x.Key == "children.q");
            Assert.Equal(3, output.Count(x => x.Key == "fq"));
        }

        [Fact]
        public void TheFormatAndTheMacros_AreForced()
        {
            var output = Build(out _, ("q", "*"), ("wt", "xml"), ("expandMacros", "true"), ("distrib", "true"));

            Assert.NotNull(output);
            Assert.Equal("json", Assert.Single(output, x => x.Key == "wt").Value);
            Assert.Equal("false", Assert.Single(output, x => x.Key == "expandMacros").Value);
            Assert.Equal("false", Assert.Single(output, x => x.Key == "distrib").Value);
        }

        [Fact]
        public void TheFacets_AreWrittenAnew()
        {
            var output = Build(out var error, ("q", "*"), ("json.facet", " { \"checksums\" : {\"limit\":-1, \"type\":\"terms\",\"field\":\"\\u0063hecksum\",\"mincount\":2, \"sort\":\"count desc\"} } "));

            Assert.Null(error);
            Assert.NotNull(output);
            Assert.Equal("{\"checksums\":{\"limit\":-1,\"type\":\"terms\",\"field\":\"checksum\",\"mincount\":2,\"sort\":\"count desc\"}}", Assert.Single(output, x => x.Key == "json.facet").Value);
        }

        [Theory]
        [InlineData("q", "name:a\\ b\\(1\\)")]
        [InlineData("fq", "path:\\/Homes\\/alice\\/Trip\\ \\(2024\\)\\/")]
        [InlineData("fq", "{!terms f=checksum}a,b")]
        public void WhatIsEscapedOfANameOrAPath_IsPassedOnAsItWas(string name, string value)
        {
            var output = Build(out var error, ("q", "*"), (name, value));

            Assert.Null(error);
            Assert.NotNull(output);
            Assert.Contains(output, x => x.Key == name && x.Value == value);
        }

        [Theory]
        [InlineData("shards")]
        [InlineData("shards.qt")]
        [InlineData("qt")]
        [InlineData("stream.url")]
        [InlineData("stream.file")]
        [InlineData("stream.body")]
        [InlineData("collection")]
        [InlineData("_route_")]
        [InlineData("useParams")]
        [InlineData("json")]
        [InlineData("json.params")]
        [InlineData("json.queries")]
        [InlineData("debug")]
        [InlineData("tr")]
        [InlineData("other.q")]
        [InlineData("children.fromIndex")]
        [InlineData("children.shards")]
        public void WhatIsNotKnown_IsDropped(string name)
        {
            var output = Build(out var error, ("q", "*"), (name, "other"));

            Assert.Null(error);
            Assert.NotNull(output);
            Assert.DoesNotContain(output, x => x.Key == name);
        }

        [Theory]
        [InlineData("q", "{!join fromIndex=other from=id to=id}*:*")]
        [InlineData("q", "{!join from=id to=parents}name:x")]
        [InlineData("fq", "_query_:\"{!join FROMINDEX=other from=id to=id}*:*\"")]
        [InlineData("fq", "{! join from=id to=id}*:*")]
        [InlineData("fq", "{!type=join from=id to=id}*:*")]
        [InlineData("fq", "{!v=$q}")]
        [InlineData("fq", "{!graph from=id to=parents}id:x")]
        [InlineData("fl", "id,other:[subquery fromIndex=other]")]
        [InlineData("children.q", "{!join fromIndex=other from=id to=id}*:*")]
        [InlineData("q", "${secret}")]
        [InlineData("fq", "{!${parser} f=id}x")]
        [InlineData("defType", "join")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"query\",\"q\":\"{!join fromIndex=other from=id to=id}*:*\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"query\",\"q\":\"{\\u0021join from\\u0049ndex=other from=id to=id}*:*\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"query\",\"q\":\"name:x\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"checksum\",\"domain\":{\"join\":{\"from\":\"id\",\"to\":\"id\"}}}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"checksum\",\"facet\":{\"y\":\"unique(id)\"}}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"{!join from=id to=id}\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"checksum\",\"sort\":\"sum(width) desc\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"checksum\",\"limit\":\"-1\"}}")]
        [InlineData("json.facet", "{\"x\":{\"type\":\"terms\",\"field\":\"checksum\",\"type\":\"query\"}}")]
        [InlineData("json.facet", "{\"x\":{\"field\":\"checksum\"}}")]
        [InlineData("json.facet", "{\"x\":\"unique(checksum)\"}")]
        [InlineData("json.facet", "{x:{type:terms,field:checksum}}")]
        [InlineData("json.facet", "[]")]
        [InlineData("json.facet", "")]
        [InlineData("fq", "_query_:\"{\\!join from\\Index=other from=id to=id}*:*\"")]
        [InlineData("fq", "_query_:\"{\\u0021join from\\u0049ndex=other from=id to=id}*:*\"")]
        [InlineData("fq", "_query_:\"{\\\\\\u0021join from=id to=id}*:*\"")]
        [InlineData("q", "{\\!graph from=id to=parents}id:x")]
        [InlineData("fq", "{!field type=join from=id to=id}*:*")]
        public void WhatReachesElsewhere_IsRefused(string name, string value)
        {
            var output = Build(out var error, ("q", "*"), (name, value));

            Assert.Null(output);
            Assert.False(string.IsNullOrEmpty(error));
        }
    }
}
