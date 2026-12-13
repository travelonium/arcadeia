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

        private static byte[] Image(ImageMagick.MagickFormat format, uint width = 40, uint height = 20)
        {
            using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, width, height) { Format = format };

            return image.ToByteArray();
        }

        [Fact]
        public void APicture_IsSet_Replaced_AndRemoved()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;

            Assert.Null(user.Picture);
            Assert.Null(store.GetPicture(user.Id));

            var first = store.SetPicture(user.Id, [1, 2, 3])!;

            Assert.NotNull(first.Picture);
            Assert.Equal([1, 2, 3], store.GetPicture(user.Id));

            // Another is told from the one before, for it not to be shown in its place
            var second = store.SetPicture(user.Id, [4, 5])!;

            Assert.NotEqual(first.Picture, second.Picture);
            Assert.Equal([4, 5], store.GetPicture(user.Id));

            Assert.Null(store.SetPicture(user.Id, null)!.Picture);
            Assert.Null(store.GetPicture(user.Id));
            Assert.Null(store.SetPicture("nobody", [1]));
        }

        [Fact]
        public void APicture_IsKept_ThroughAChangeOfTheUser_AndAReload_AndGoesWithThem()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;
            var version = store.SetPicture(user.Id, [1, 2, 3])!.Picture;

            // As they were read before they had it
            user.Disabled = true;
            Assert.True(store.Update(user));
            Assert.Equal(version, store.Get(user.Id)!.Picture);

            // Setting it ends no session
            var stamp = store.Get(user.Id)!.Stamp;
            Assert.Equal(stamp, store.SetPicture(user.Id, [9])!.Stamp);

            var reloaded = CreateStore();
            Assert.NotNull(reloaded.Get(user.Id)!.Picture);
            Assert.Equal([9], reloaded.GetPicture(user.Id));

            Assert.True(reloaded.Delete(user.Id));
            Assert.Null(reloaded.GetPicture(user.Id));
        }

        [Theory]
        [InlineData(ImageMagick.MagickFormat.Png)]
        [InlineData(ImageMagick.MagickFormat.Jpeg)]
        [InlineData(ImageMagick.MagickFormat.WebP)]
        [InlineData(ImageMagick.MagickFormat.Gif)]
        public void APicture_IsMadeASquareJpeg_OfAnImage(ImageMagick.MagickFormat format)
        {
            var made = ProfilePicture.Make(Image(format));

            Assert.NotNull(made);

            var info = new ImageMagick.MagickImageInfo(made);

            Assert.Equal(ImageMagick.MagickFormat.Jpeg, info.Format);
            Assert.Equal(ProfilePicture.Size, info.Width);
            Assert.Equal(ProfilePicture.Size, info.Height);
        }

        [Fact]
        public void APicture_IsNotMade_OfAnImageWiderThanTheLimit()
        {
            // A small file can carry a large canvas; one past the dimension limit is refused before it's decoded.
            Assert.Null(ProfilePicture.Make(Image(ImageMagick.MagickFormat.Png, ProfilePicture.MaximumDimension + 1, 8)));
        }

        [Fact]
        public void APicture_IsNotMade_OfWhatIsNotOneOfTheImagesTaken()
        {
            Assert.Null(ProfilePicture.Make([]));
            Assert.Null(ProfilePicture.Make(System.Text.Encoding.UTF8.GetBytes("not an image at all")));
            // Read by what they hold, which is more than a picture, whatever they're named
            Assert.Null(ProfilePicture.Make(System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>")));
            Assert.Null(ProfilePicture.Make(System.Text.Encoding.UTF8.GetBytes("push graphic-context\nviewbox 0 0 10 10\npop graphic-context")));
            Assert.Null(ProfilePicture.Make(Image(ImageMagick.MagickFormat.Bmp)));
            Assert.Null(ProfilePicture.Make(Image(ImageMagick.MagickFormat.Tiff)));
        }

        [Fact]
        public void ANickname_IsSet_Kept_AndTakenAway_WithoutEndingASession()
        {
            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;

            Assert.Null(user.Nickname);

            user.Nickname = "  Alice in Wonderland ";
            Assert.True(store.Update(user));

            var updated = store.Get(user.Id)!;

            Assert.Equal("Alice in Wonderland", updated.Nickname);
            Assert.Equal(user.Stamp, updated.Stamp);
            Assert.Equal("alice", updated.Username);

            // They're still found by the name they sign in with, and by that alone
            Assert.NotNull(store.Find("alice"));
            Assert.Null(store.Find("Alice in Wonderland"));

            Assert.Equal("Alice in Wonderland", CreateStore().Get(user.Id)!.Nickname);

            updated.Nickname = "   ";
            Assert.True(store.Update(updated));
            Assert.Null(store.Get(user.Id)!.Nickname);
        }

        [Fact]
        public void ANickname_IsOfOneLine_AndNoLongerThanItMayBe()
        {
            Assert.True(Nicknames.IsValid(null));
            Assert.True(Nicknames.IsValid("Ömer 🎬 O'Neil"));
            Assert.True(Nicknames.IsValid(new string('a', Nicknames.MaximumLength)));
            Assert.False(Nicknames.IsValid(new string('a', Nicknames.MaximumLength + 1)));
            Assert.False(Nicknames.IsValid("two\nlines"));
            Assert.Null(Nicknames.Normalize(" \t "));

            var store = CreateStore();
            var user = store.Create("alice", "correct horse", UserRoles.User)!;

            user.Nickname = "two\nlines";
            Assert.Throws<ArgumentException>(() => store.Update(user));
        }

        [Fact]
        public void ADatabase_FromBeforeTheNicknames_IsGivenThem()
        {
            Directory.CreateDirectory(_directory);

            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DatabasePath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE Users (Id TEXT PRIMARY KEY NOT NULL, Username TEXT NOT NULL UNIQUE, PasswordHash TEXT NOT NULL, Role TEXT NOT NULL,
                                        Core TEXT NULL, Folders TEXT NOT NULL DEFAULT '[]', Disabled INTEGER NOT NULL DEFAULT 0, Stamp TEXT NOT NULL, Created TEXT NOT NULL);
                    INSERT INTO Users (Id, Username, PasswordHash, Role, Stamp, Created) VALUES ('1', 'old', 'x', 'Admin', 's', '2026-01-01T00:00:00.0000000Z');
                    """;
                command.ExecuteNonQuery();
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var store = CreateStore();
            var user = store.Get("1")!;

            Assert.Equal("old", user.Username);
            Assert.Null(user.Nickname);

            user.Nickname = "Old Timer";
            Assert.True(store.Update(user));
            Assert.Equal("Old Timer", CreateStore().Get("1")!.Nickname);
        }

        private static async Task<bool> Passes(bool enabled, object? resource, bool admin = false, string? role = null)
        {
            var settings = Activator.CreateInstance<Arcadeia.Configuration.Settings>();
            settings.Security = new Arcadeia.Configuration.SecuritySettings
            {
                Library = new Arcadeia.Configuration.SecurityLibrarySettings { ReadOnly = false },
                Settings = new Arcadeia.Configuration.SecuritySettingsSettings { ReadOnly = false },
                Authentication = new Arcadeia.Configuration.SecurityAuthenticationSettings { Enabled = enabled },
            };

            var user = role is null
                ? new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity())
                : new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new(System.Security.Claims.ClaimTypes.Role, role)], "test"));

            var requirement = new AccessRequirement(admin);
            var context = new Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext([requirement], user, resource);

            await new AccessHandler(Microsoft.Extensions.Options.Options.Create(settings)).HandleAsync(context);

            return context.HasSucceeded;
        }

        private static Microsoft.AspNetCore.Http.HttpContext Request(bool endpoint)
        {
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();

            if (endpoint) Microsoft.AspNetCore.Http.EndpointHttpContextExtensions.SetEndpoint(context, new Microsoft.AspNetCore.Http.Endpoint(_ => Task.CompletedTask, null, "test"));

            return context;
        }

        [Fact]
        public async Task TheInterface_IsServedToOneWhoHasNotSignedIn_AndNothingElseIs()
        {
            // What no endpoint answers is the interface itself, where one signs in
            Assert.True(await Passes(enabled: true, Request(endpoint: false)));

            // What it asks for is of the endpoints, and so is what a hub is asked
            Assert.False(await Passes(enabled: true, Request(endpoint: true)));
            Assert.False(await Passes(enabled: true, resource: new object()));
            Assert.False(await Passes(enabled: true, resource: null));

            // Nor is what's an admin's alone, whatever answers it
            Assert.False(await Passes(enabled: true, Request(endpoint: false), admin: true));
        }

        [Fact]
        public async Task AnEndpoint_IsForThoseSignedIn_AndAnAdminsForAnAdmin()
        {
            Assert.True(await Passes(enabled: true, Request(endpoint: true), role: UserRoles.User));
            Assert.False(await Passes(enabled: true, Request(endpoint: true), admin: true, role: UserRoles.User));
            Assert.True(await Passes(enabled: true, Request(endpoint: true), admin: true, role: UserRoles.Admin));

            // Everyone passes on a public instance
            Assert.True(await Passes(enabled: false, Request(endpoint: true), admin: true));
        }
    }
}
