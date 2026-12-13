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
    // When taking a folder out of a library partly fails, the folder is given back to the user. That
    // write must not revert what changed on the account while the index was being cleaned.
    public class UserStoreAddFoldersTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "arcadeia-users-" + Guid.NewGuid().ToString("N") + ".sqlite");

        private UserStore NewStore() => new(_path, NullLogger<UserStore>.Instance);

        public void Dispose()
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        [Fact]
        public void AddFolders_AddsThemOnceAndKeepsTheRest()
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice")!;

            var admin = store.Get(user.Id)!;
            admin.Folders = ["/A"];
            Assert.True(store.Update(admin));

            var result = store.AddFolders(user.Id, ["/A", "/B"]);

            Assert.Equal(["/A", "/B"], result!.Folders);
        }

        [Fact]
        public void AddFolders_DoesNotRevertAConcurrentChange()
        {
            var store = NewStore();
            var user = store.Create("alice", "Password-123", UserRoles.User, core: "u_alice")!;

            // The removal read its copy here, then the account changed while the index was cleaned
            var changed = store.SetPassword(user.Id, "Another-456")!;
            var disabled = store.Get(user.Id)!;
            disabled.Disabled = true;
            Assert.True(store.Update(disabled));
            store.SetNickname(user.Id, "Ally");
            var before = store.Get(user.Id)!;

            var result = store.AddFolders(user.Id, ["/Failed"])!;

            Assert.Equal(["/Failed"], result.Folders);
            Assert.Equal(changed.PasswordHash, result.PasswordHash);
            Assert.True(result.Disabled);
            Assert.Equal("Ally", result.Nickname);
            Assert.Equal(before.Stamp, result.Stamp);
        }

        [Fact]
        public void AddFolders_ForNoSuchUser_IsNull()
        {
            Assert.Null(NewStore().AddFolders("nobody", ["/A"]));
        }
    }
}
