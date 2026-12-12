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
using Arcadeia.Users;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    public class UserStoreTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "arcadeia-users-" + Guid.NewGuid().ToString("N"));

        private string DatabasePath => Path.Combine(_directory, "Users.sqlite");

        private UserStore CreateStore() => new(DatabasePath, NullLogger<UserStore>.Instance);

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        [Fact]
        public void TheFirstUser_IsCreatedOnlyOnce()
        {
            var store = CreateStore();

            Assert.False(store.Any);
            Assert.NotNull(store.Create("admin", "correct horse", UserRoles.Admin, first: true));
            Assert.Null(store.Create("other", "correct horse", UserRoles.Admin, first: true));
            Assert.Single(store.All);
        }

        [Fact]
        public void AName_IsTakenOnce_WhateverItsCase()
        {
            var store = CreateStore();

            Assert.NotNull(store.Create("Alice", "correct horse", UserRoles.User));
            Assert.Null(store.Create("alice", "correct horse", UserRoles.User));
            Assert.Equal("alice", store.Find(" ALICE ")?.Username);
        }

        [Theory]
        [InlineData("")]
        [InlineData("..")]
        [InlineData("a/b")]
        [InlineData("../etc")]
        [InlineData(".hidden")]
        [InlineData("a..b")]
        [InlineData("trailing.")]
        [InlineData("with space")]
        [InlineData("averyveryveryveryveryverylongusername")]
        public void AnUnsafeName_IsRefused(string username)
        {
            Assert.Throws<ArgumentException>(() => CreateStore().Create(username, "correct horse", UserRoles.User));
        }

        [Fact]
        public void AShortPassword_IsRefused()
        {
            Assert.Throws<ArgumentException>(() => CreateStore().Create("alice", "short", UserRoles.User));
        }

        [Fact]
        public void ThePassword_IsVerifiedAndNeverStored()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;

            Assert.True(store.VerifyPassword(user, "correct horse"));
            Assert.False(store.VerifyPassword(user, "wrong horse"));
            Assert.False(store.VerifyPassword(user, ""));
            Assert.DoesNotContain("correct horse", user.PasswordHash);
        }

        [Fact]
        public void TheUsers_AreStillThereOnceReopened()
        {
            var created = CreateStore().Create("alice", "correct horse", UserRoles.Admin, core: "u_1")!;
            var user = CreateStore().Get(created.Id);

            Assert.NotNull(user);
            Assert.Equal("alice", user.Username);
            Assert.Equal(UserRoles.Admin, user.Role);
            Assert.Equal("u_1", user.Core);
            Assert.Equal(created.Stamp, user.Stamp);
        }

        [Fact]
        public void TheStamp_ChangesWithWhatEndsTheSessions()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;
            var stamp = user.Stamp;

            // The folders of a user have nothing to do with their sessions
            user.Folders = ["/Network/Photos"];
            Assert.True(store.Update(user));
            Assert.Equal(stamp, store.Get(user.Id)!.Stamp);
            Assert.Equal(["/Network/Photos"], store.Get(user.Id)!.Folders);

            user.Role = UserRoles.Admin;
            Assert.True(store.Update(user));
            var promoted = store.Get(user.Id)!.Stamp;
            Assert.NotEqual(stamp, promoted);

            var changed = store.SetPassword(user.Id, "another horse")!;
            Assert.NotEqual(promoted, changed.Stamp);
            Assert.True(store.VerifyPassword(changed, "another horse"));

            changed.Disabled = true;
            Assert.True(store.Update(changed));
            Assert.NotEqual(changed.Stamp, store.Get(user.Id)!.Stamp);
        }

        [Fact]
        public void TheName_NeverChanges()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;

            user.Username = "bob";
            store.Update(user);

            Assert.Equal("alice", store.Get(user.Id)!.Username);
        }

        [Fact]
        public void TheAdmins_AreCountedWithoutTheDisabled()
        {
            var store = CreateStore();
            var first = store.Create("first", "correct horse", UserRoles.Admin)!;
            store.Create("second", "correct horse", UserRoles.Admin);
            store.Create("third", "correct horse", UserRoles.User);

            Assert.Equal(2, store.Admins);

            first.Disabled = true;
            store.Update(first);

            Assert.Equal(1, store.Admins);
            Assert.True(store.Delete(first.Id));
            Assert.Null(store.Get(first.Id));
        }

        [Theory]
        [InlineData("username=me,password=secret,vers=3.0", "username=me,password=********,vers=3.0")]
        [InlineData("ro", "ro")]
        [InlineData("", "")]
        [InlineData(null, null)]
        public void ThePasswordsOfTheMounts_AreMasked(string? options, string? expected)
        {
            Assert.Equal(expected, MountOptions.Masked(options));
        }

        [Theory]
        // the mask stands for what's stored
        [InlineData("username=me,password=********,vers=3.0", "username=me,password=secret", "username=me,password=secret,vers=3.0")]
        // a new password replaces it
        [InlineData("username=me,password=new", "username=me,password=secret", "username=me,password=new")]
        // a mask with nothing stored is no password
        [InlineData("username=me,password=********", "username=me", "username=me")]
        [InlineData("username=me,password=********", null, "username=me")]
        public void AMaskedPassword_IsRestored(string options, string? stored, string expected)
        {
            Assert.Equal(expected, MountOptions.Restored(options, stored));
        }
    }
}
