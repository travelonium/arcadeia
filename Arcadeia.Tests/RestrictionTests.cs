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

using Moq;
using Xunit;
using Arcadeia.Hubs;
using Arcadeia.Users;
using Arcadeia.Services;
using Arcadeia.Configuration;
using Arcadeia.Solr;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace Arcadeia.Tests
{
    public class RestrictionTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "arcadeia-restrictions-" + Guid.NewGuid().ToString("N"));

        private string DatabasePath => Path.Combine(_directory, "Users.sqlite");

        private RestrictionStore CreateStore() => new(DatabasePath);

        private static User Someone(string id, string role = UserRoles.User, string? core = "u_core") => new()
        {
            Id = id,
            Username = id,
            PasswordHash = "",
            Role = role,
            Core = core,
            Stamp = "",
        };

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
            GC.SuppressFinalize(this);
        }

        [Fact]
        public void WhatIsHidden_IsNotInTheLibrary_NorIsWhatIsInIt_ButWhatIsBesideItIs()
        {
            var folders = new LibraryFolders("a", null, null, ["/Media"], []) { Hidden = ["/Media/Private", "/Media/Films/secret.mp4"] };

            Assert.False(folders.Contains("/Media/Private"));
            Assert.False(folders.Contains("/Media/Private/"));
            Assert.False(folders.Contains("/Media/Private/Deep/clip.mp4"));
            Assert.False(folders.Contains("/Media/Films/secret.mp4"));
            Assert.False(folders.Contains("/Media/Films/../Private/clip.mp4"));

            Assert.True(folders.Contains("/Media"));
            Assert.True(folders.Contains("/Media/Films"));
            Assert.True(folders.Contains("/Media/Films/secret.mp4.txt"));
            Assert.True(folders.Contains("/Media/Private2/clip.mp4"));

            // A disk may take small and capital letters for one, so another spelling is no way around it
            Assert.False(folders.Contains("/Media/private/clip.mp4"));
            Assert.False(folders.Contains("/Media/FILMS/Secret.MP4"));
        }

        [Fact]
        public void ARule_IsOfUsersAndOfTheRole_IsKeptThroughAReload_AndGoesWhenItIsOfNobody()
        {
            var store = CreateStore();

            store.Set("/Media/Private/", ["b", "a"], [UserRoles.User]);

            store = CreateStore();

            var rule = Assert.Single(store.All);

            Assert.Equal("/Media/Private", rule.Path);
            Assert.Equal(["a", "b"], rule.Users);
            Assert.Equal([UserRoles.User], rule.Roles);
            Assert.NotNull(store.Of("/Media/Private"));

            store.Set("/Media/Private", [], []);

            Assert.Empty(store.All);
            Assert.Empty(CreateStore().All);
        }

        [Fact]
        public void WhatIsHiddenFromAUser_IsWhatNamesThemOrTheirRole_AndNothingIsFromAnAdmin()
        {
            var store = CreateStore();

            store.Set("/Media/One", ["a"], []);
            store.Set("/Media/Two", [], [UserRoles.User]);
            store.Set("/Media/Three", ["b"], []);

            Assert.Equal(["/Media/One", "/Media/Two"], store.HiddenFrom(Someone("a")).Order());
            Assert.Equal(["/Media/Three", "/Media/Two"], store.HiddenFrom(Someone("b")).Order());
            Assert.Empty(store.HiddenFrom(Someone("a", UserRoles.Admin)));
        }

        [Fact]
        public void ARule_GoesWithWhatIsMoved_AndSoDoThoseOfWhatIsInIt()
        {
            var store = CreateStore();

            store.Set("/Media/Old", ["a"], []);
            store.Set("/Media/Old/Sub/clip.mp4", ["b"], []);
            store.Set("/Media/Older", ["c"], []);

            var version = store.Version;

            store.Move("/Media/Old", "/Media/New");

            Assert.Equal(["/Media/New", "/Media/New/Sub/clip.mp4", "/Media/Older"], store.All.Select(rule => rule.Path));
            Assert.Equal(["b"], store.Of("/Media/New/Sub/clip.mp4")!.Users);
            Assert.NotEqual(version, store.Version);
            Assert.Equal(3, CreateStore().All.Count);
        }

        [Fact]
        public void TheRules_OfWhatIsDeleted_AndOfAUserWhoIsGone_AreRemoved()
        {
            var store = CreateStore();

            store.Set("/Media/Old", ["a"], []);
            store.Set("/Media/Old/Sub", ["a", "b"], []);
            store.Set("/Media/Kept", ["a", "b"], []);
            store.Set("/Media/Gone", ["a"], []);

            store.RemoveUnder("/Media/Old");

            Assert.Equal(["/Media/Gone", "/Media/Kept"], store.All.Select(rule => rule.Path));

            store.RemoveUser("a");

            var rule = Assert.Single(store.All);

            Assert.Equal("/Media/Kept", rule.Path);
            Assert.Equal(["b"], rule.Users);
        }

        [Fact]
        public void TheFoldersAbove_TellWhatElseHidesAPath_TheNearestLast()
        {
            var store = CreateStore();

            store.Set("/Media", ["a"], []);
            store.Set("/Media/Films", ["b"], []);
            store.Set("/Media/Films/clip.mp4", ["c"], []);
            store.Set("/Media/Films2", ["d"], []);

            Assert.Equal(["/Media", "/Media/Films"], store.Above("/Media/Films/clip.mp4").Select(rule => rule.Path));
            Assert.Empty(store.Above("/Media"));
        }

        /// <summary>
        /// Three users over the libraries of three cores: an admin with the library there was before
        /// the users, and two users with a library each, all of the one folder.
        /// </summary>
        private (RestrictionService service, RestrictionStore store, Dictionary<string, Mock<ISolrIndexService<Models.MediaContainer>>> indexes, Mock<IScannerService> scanner, List<User> users) CreateService()
        {
            var store = CreateStore();

            List<User> people = [Someone("admin", UserRoles.Admin, core: null), Someone("a", core: "u_a"), Someone("b", core: "u_b")];

            var users = new Mock<IUserStore>();
            users.Setup(m => m.All).Returns(() => people);

            var indexes = new Dictionary<string, Mock<ISolrIndexService<Models.MediaContainer>>>();
            var libraries = new Mock<IMediaLibraryProvider>();

            IMediaLibrary Library(string core, User owner, bool isDefault)
            {
                var index = indexes[core] = new Mock<ISolrIndexService<Models.MediaContainer>>();
                index.Setup(m => m.DeleteAt(It.IsAny<string>())).Returns(true);

                var library = new Mock<IMediaLibrary>();
                library.Setup(m => m.Core).Returns(core);
                library.Setup(m => m.Index).Returns(index.Object);
                library.Setup(m => m.Folders).Returns(() => new LibraryFolders(owner.Id, null, null, ["/Media"], []) { Hidden = isDefault ? [] : store.HiddenFrom(owner) });
                library.Setup(m => m.Contains(It.IsAny<string?>())).Returns((string? path) => library.Object.Folders.Contains(path));

                return library.Object;
            }

            var original = Library("Library", people[0], true);
            var a = Library("u_a", people[1], false);
            var b = Library("u_b", people[2], false);

            libraries.Setup(m => m.Default).Returns(original);
            libraries.Setup(m => m.For("Library")).Returns(original);
            libraries.Setup(m => m.For("u_a")).Returns(a);
            libraries.Setup(m => m.For("u_b")).Returns(b);

            var scanner = new Mock<IScannerService>();
            scanner.Setup(m => m.QueueScan(It.IsAny<IMediaLibrary>(), It.IsAny<string>())).Returns(true);

            var settings = Activator.CreateInstance<Settings>();
            settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = true },
            };

            var service = new RestrictionService(store, users.Object, libraries.Object, scanner.Object,
                                                 new NotificationService(Mock.Of<IHubContext<SignalRHub>>(), Options.Create(settings)),
                                                 NullLogger<RestrictionService>.Instance);

            return (service, store, indexes, scanner, people);
        }

        [Fact]
        public async Task WhatIsHiddenFromAUser_IsTakenOutOfTheirIndexAlone()
        {
            var (service, _, indexes, scanner, _) = CreateService();

            await service.SetAsync("/Media/Private", ["a"], []);

            indexes["u_a"].Verify(m => m.DeleteAt("/Media/Private"), Times.Once);
            indexes["u_b"].Verify(m => m.DeleteAt(It.IsAny<string>()), Times.Never);
            indexes["Library"].Verify(m => m.DeleteAt(It.IsAny<string>()), Times.Never);
            scanner.Verify(m => m.QueueScan(It.IsAny<IMediaLibrary>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task WhatIsHiddenFromTheRole_IsTakenOutOfTheIndexOfEveryUser_AndNeverOfTheOriginalLibrary()
        {
            var (service, _, indexes, _, people) = CreateService();

            // Even when the one who has the original library is no longer an admin
            people[0].Role = UserRoles.User;

            await service.SetAsync("/Media/clip.mp4", [], [UserRoles.User]);

            indexes["u_a"].Verify(m => m.DeleteAt("/Media/clip.mp4"), Times.Once);
            indexes["u_b"].Verify(m => m.DeleteAt("/Media/clip.mp4"), Times.Once);
            indexes["Library"].Verify(m => m.DeleteAt(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task WhatIsNoLongerHidden_IsScannedAgain_UnlessAFolderItIsInStillHidesIt()
        {
            var (service, _, indexes, scanner, _) = CreateService();

            await service.SetAsync("/Media/Private", ["a", "b"], []);
            await service.SetAsync("/Media", ["b"], []);

            indexes["u_a"].Invocations.Clear();

            await service.SetAsync("/Media/Private", [], []);

            scanner.Verify(m => m.QueueScan(It.Is<IMediaLibrary>(library => library.Core == "u_a"), "/Media/Private"), Times.Once);
            scanner.Verify(m => m.QueueScan(It.Is<IMediaLibrary>(library => library.Core == "u_b"), It.IsAny<string>()), Times.Never);
            indexes["u_a"].Verify(m => m.DeleteAt(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task TheRole_DecidesWhatIsHidden_SoAChangeOfItIsFollowed()
        {
            var (service, _, indexes, scanner, people) = CreateService();

            await service.SetAsync("/Media/Private", [], [UserRoles.User]);

            // Made an admin, they have it again
            var before = service.Snapshot();
            people[1].Role = UserRoles.Admin;
            await service.ApplyAsync(before);

            scanner.Verify(m => m.QueueScan(It.Is<IMediaLibrary>(library => library.Core == "u_a"), "/Media/Private"), Times.Once);

            // And a user again, they don't
            indexes["u_a"].Invocations.Clear();
            before = service.Snapshot();
            people[1].Role = UserRoles.User;
            await service.ApplyAsync(before);

            indexes["u_a"].Verify(m => m.DeleteAt("/Media/Private"), Times.Once);
        }

        [Fact]
        public async Task WhatIsMoved_StaysHiddenWhereItHasGone()
        {
            var (service, store, indexes, _, _) = CreateService();

            await service.SetAsync("/Media/Old", ["a"], []);
            await service.MoveAsync("/Media/Old", "/Media/New");

            Assert.Equal(["/Media/New"], store.HiddenFrom(Someone("a")));
            indexes["u_a"].Verify(m => m.DeleteAt("/Media/New"), Times.Once);
        }
    }
}
