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
    // Passwords in mount options never leave the server: Masked replaces them, and Restored puts the
    // stored password back when the client sends the mask. The two must round-trip, including when a
    // plain flag option follows the password, so saving masked settings back keeps every option.
    public class MountOptionsTests
    {
        [Theory]
        [InlineData("username=nas,password=secret,vers=3.0")]
        [InlineData("username=nas,password=secret")]
        [InlineData("password=secret,ro")]
        [InlineData("ro,password=secret,username=nas")]
        [InlineData("username=nas")]
        public void Restoring_AMaskedOption_GivesBackTheStored(string options)
        {
            // What the client gets is the masked text; sending it back with the stored original must
            // reproduce the original exactly, flag options such as "ro" kept.
            Assert.Equal(options, MountOptions.Restored(MountOptions.Masked(options), options));
        }

        [Fact]
        public void Masking_ReplacesThePassword()
        {
            Assert.Equal("username=nas,password=********,ro", MountOptions.Masked("username=nas,password=secret,ro"));
        }

        [Fact]
        public void Masking_LeavesOptionsWithoutAPasswordAlone()
        {
            Assert.Equal("username=nas,ro", MountOptions.Masked("username=nas,ro"));
        }
    }
}
