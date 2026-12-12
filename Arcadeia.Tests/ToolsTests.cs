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

namespace Arcadeia.Tests
{
    public class ToolsTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "arcadeia-tests-" + Guid.NewGuid().ToString("N"));

        public ToolsTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Fact]
        public void Executable_IsOfTheConfiguredPathThenTheUpdatedOneThenTheOneOnThePath()
        {
            string file = "ffmpeg" + Platform.Extension.Executable;
            string configured = Path.Combine(_root, "configured");

            // nothing is configured and nothing was updated
            Assert.Equal(file, Tools.Executable(null, null, "ffmpeg"));
            Assert.Equal(file, Tools.Executable("", _root, "ffmpeg"));

            File.WriteAllText(Path.Combine(_root, file), "");

            // the updated one is there, though not of ffprobe
            Assert.Equal(Path.Combine(_root, file), Tools.Executable(null, _root, "ffmpeg"));
            Assert.Equal("ffprobe" + Platform.Extension.Executable, Tools.Executable(null, _root, "ffprobe"));

            // a configured path is the one, whether the tool is in it or not
            Assert.Equal(Path.Combine(configured, file), Tools.Executable(configured, _root, "ffmpeg"));
        }

        [Theory]
        [InlineData("8.1.1", "9.1", -1)]
        [InlineData("9.1", "9.1", 0)]
        [InlineData("9.1", "9.1.0", 0)]
        [InlineData("9.1.1", "9.1", 1)]
        [InlineData("9.10", "9.9", 1)]
        [InlineData("n8.1.1-static", "8.1.1", 0)]
        [InlineData("v1.9.6", "1.9.2", 1)]
        [InlineData("2026.12.06", "2026.12.6", 0)]
        [InlineData("2026.07.04", "2026.12.06", -1)]
        [InlineData("7.1.2-21", "7.1.2", 0)]
        [InlineData(null, "1.0", -1)]
        [InlineData("1.0", null, 1)]
        [InlineData("unknown", null, 0)]
        public void CompareVersions_IsByTheirNumbers(string? first, string? second, int expected)
        {
            Assert.Equal(expected, Math.Sign(Tools.CompareVersions(first, second)));
        }
    }
}
