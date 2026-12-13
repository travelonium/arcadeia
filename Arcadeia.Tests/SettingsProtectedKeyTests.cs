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
using System.Text.Json.Nodes;
using Arcadeia.Controllers;
using Microsoft.Extensions.Configuration;

namespace Arcadeia.Tests
{
    // The location of the index and the user store is set where the instance is deployed. If a
    // client could move it through the settings endpoint, the next start would open an empty user
    // store and reopen the first-admin setup to anyone. The guard refuses a change to that location
    // however the key is written, but leaves an unchanged value alone so a settings round-trip works.
    public class SettingsProtectedKeyTests
    {
        private static readonly string[] Protected = ["Thumbnails:Database"];
        private static readonly string[] Forbidden = ["Security:Authentication"];

        private static IConfiguration Current() => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Thumbnails:Database:Path"] = "data",
                ["Thumbnails:Database:Name"] = "Thumbnails.sqlite",
                ["Thumbnails:Video:Width"] = "640",
                ["Security:Authentication:Enabled"] = "true",
            })
            .Build();

        private static IReadOnlyList<string> Changes(string json) =>
            SettingsController.ProtectedKeyChanges((JsonObject)JsonNode.Parse(json)!, Current(), Protected, Forbidden);

        [Fact]
        public void NestedChangeToTheDatabasePath_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database:Path"], Changes("""{"Thumbnails":{"Database":{"Path":"elsewhere"}}}"""));
        }

        [Fact]
        public void ColonKeyInsideThumbnails_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database:Path"], Changes("""{"Thumbnails":{"Database:Path":"elsewhere"}}"""));
        }

        [Fact]
        public void TopLevelColonKey_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database:Path"], Changes("""{"Thumbnails:Database:Path":"elsewhere"}"""));
        }

        [Fact]
        public void ChangingTheDatabaseName_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database:Name"], Changes("""{"Thumbnails":{"Database":{"Name":"Other.sqlite"}}}"""));
        }

        [Fact]
        public void TheSameValueSentBack_IsAllowed()
        {
            Assert.Empty(Changes("""{"Thumbnails":{"Database":{"Path":"data","Name":"Thumbnails.sqlite"}}}"""));
        }

        [Fact]
        public void AnUnrelatedThumbnailsChange_IsAllowed()
        {
            Assert.Empty(Changes("""{"Thumbnails":{"Video":{"Width":320}}}"""));
        }

        [Fact]
        public void NullingTheDatabasePath_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database:Path"], Changes("""{"Thumbnails":{"Database":{"Path":null}}}"""));
        }

        [Fact]
        public void NestedAuthentication_IsRefused_EvenWithTheCurrentValue()
        {
            Assert.Equal(["Security:Authentication:Enabled"], Changes("""{"Security":{"Authentication":{"Enabled":true}}}"""));
        }

        [Fact]
        public void LowerCaseNestedAuthentication_IsRefused()
        {
            Assert.Equal(["Security:authentication:Enabled"], Changes("""{"Security":{"authentication":{"Enabled":false}}}"""));
        }

        [Fact]
        public void ColonKeyAuthentication_IsRefused()
        {
            Assert.Equal(["Security:Authentication:Enabled"], Changes("""{"Security":{"Authentication:Enabled":false}}"""));
        }

        [Fact]
        public void NullingAnAncestorOfAForbiddenKey_IsRefused()
        {
            // {"Security":null} replaces the whole section and clears Security:Authentication without naming it
            Assert.Equal(["Security:Authentication"], Changes("""{"Security":null}"""));
        }

        [Fact]
        public void ReplacingAForbiddenAncestorWithAnArray_IsRefused()
        {
            Assert.Equal(["Security:Authentication"], Changes("""{"Security":[]}"""));
        }

        [Fact]
        public void ReplacingAForbiddenAncestorWithAScalar_IsRefused()
        {
            Assert.Equal(["Security:Authentication"], Changes("""{"Security":"off"}"""));
        }

        [Fact]
        public void NullingAnAncestorOfTheDatabasePath_IsRefused()
        {
            // {"Thumbnails":null} would clear Thumbnails:Database, the location guard's whole point
            Assert.Equal(["Thumbnails:Database"], Changes("""{"Thumbnails":null}"""));
        }

        [Fact]
        public void ReplacingTheForbiddenLeafWithAnEmptyArray_IsRefused()
        {
            // An empty array flattens to no keys, but replaces (clears) Authentication when merged
            Assert.Equal(["Security:Authentication"], Changes("""{"Security":{"Authentication":[]}}"""));
        }

        [Fact]
        public void ReplacingTheDatabaseLeafWithAnEmptyArray_IsRefused()
        {
            Assert.Equal(["Thumbnails:Database"], Changes("""{"Thumbnails":{"Database":[]}}"""));
        }

        [Theory]
        [InlineData("""{"Thumbnails":{"Database":{"Path":{}}}}""", "Thumbnails:Database")]
        [InlineData("""{"Thumbnails":{"Database":{"Name":[]}}}""", "Thumbnails:Database")]
        [InlineData("""{"Security":{"Authentication":{"Enabled":{}}}}""", "Security:Authentication")]
        public void AnEmptyContainerBelowAGuardedPrefix_IsRefused(string json, string prefix)
        {
            // It flattens to no key, but replaces the scalar leaf it lands on, clearing it
            Assert.Contains(prefix, Changes(json));
        }

        [Fact]
        public void AnEmptyContainerElsewhere_IsAllowed()
        {
            Assert.Empty(Changes("""{"Thumbnails":{"Video":{}},"Other":[]}"""));
        }
    }
}
