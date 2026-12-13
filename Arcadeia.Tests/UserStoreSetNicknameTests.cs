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
using Arcadeia.Users;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    public class UserStoreSetNicknameTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "arcadeia-users-" + Guid.NewGuid().ToString("N") + ".sqlite");

        private UserStore NewStore() => new(_path, NullLogger<UserStore>.Instance);

        public void Dispose()
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        [Fact]
        public void SetNickname_ChangesOnlyTheNickname()
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice");
            Assert.NotNull(user);

            var result = store.SetNickname(user!.Id, "Ally");

            Assert.NotNull(result);
            Assert.Equal("Ally", result!.Nickname);
            Assert.Equal(UserRoles.User, result.Role);
            Assert.False(result.Disabled);
        }

        [Fact]
        public void SetNickname_DoesNotRevertAConcurrentAdminChange()
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice");
            Assert.NotNull(user);

            // The profile request read its copy of the account here (before the admin acted);
            // SetNickname takes only the id, so that stale copy cannot be written back.

            // Admin disables the account and narrows its folders.
            var admin = store.Get(user!.Id)!;
            admin.Disabled = true;
            admin.Folders = ["/Shared/Secret"];
            Assert.True(store.Update(admin));
            var afterAdmin = store.Get(user.Id)!;

            // The in-flight profile change lands now.
            var result = store.SetNickname(user.Id, "Mallory");

            Assert.NotNull(result);
            Assert.Equal("Mallory", result!.Nickname);   // the nickname did change
            Assert.True(result.Disabled);                 // but the disable was NOT reverted
            Assert.Equal(["/Shared/Secret"], result.Folders); // nor the folder change
            Assert.Equal(afterAdmin.Stamp, result.Stamp); // stamp unchanged: the old cookie stays refused
        }

        [Fact]
        public void SetNickname_PreservesAPasswordResetDoneInBetween()
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice");
            Assert.NotNull(user);

            // Admin resets the password.
            Assert.NotNull(store.SetPassword(user!.Id, "New-Password-456"));

            var result = store.SetNickname(user.Id, "Ally");
            Assert.NotNull(result);

            // The new password is the one in force; the old one no longer verifies.
            Assert.True(store.VerifyPassword(result!, "New-Password-456"));
            Assert.False(store.VerifyPassword(result, "Password-123"));
        }

        [Fact]
        public void SetNickname_ReturnsNullForAnUnknownUser()
        {
            var store = NewStore();
            Assert.Null(store.SetNickname("nope", "Ally"));
        }

        [Theory]
        [InlineData("line\nbreak")]
        [InlineData("waaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaay too long over sixty four characters to be a valid nickname at all")]
        public void SetNickname_RejectsAnInvalidNickname(string nickname)
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice");
            Assert.NotNull(user);

            Assert.Throws<ArgumentException>(() => store.SetNickname(user!.Id, nickname));
        }
    }
}
