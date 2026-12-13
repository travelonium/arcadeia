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
using System.Security.Claims;
using Arcadeia.Hubs;
using Arcadeia.Users;
using Arcadeia.Security;
using Arcadeia.Services;
using Arcadeia.Controllers;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Arcadeia.Tests
{
    // The first admin is created with no one signed in, gated only by there being no users. An empty
    // user store happens not only on a fresh install but also when the data directory is lost or
    // moved while a library and its index remain, so a one-time token made at start and readable only
    // from the host is asked for as proof of host access. These exercise that gate end to end: the
    // token is read from its file, as an operator would.
    public class SetupTokenTests : IDisposable
    {
        private readonly string _root = Path.Combine(AppContext.BaseDirectory, "setuptoken-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
            GC.SuppressFinalize(this);
        }

        private string Data(string name) => Path.Combine(_root, name);

        private static IOptions<Settings> Options(string dataPath, bool enabled)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Thumbnails:Database:Path"] = dataPath,
                    ["Security:Authentication:Enabled"] = enabled ? "true" : "false",
                })
                .Build();

            var services = new ServiceCollection();
            services.AddOptions<Settings>().Bind(configuration);
            return services.BuildServiceProvider().GetRequiredService<IOptions<Settings>>();
        }

        private static AuthController Auth(IUserStore store, IOptions<Settings> options, ISetupToken token)
        {
            var libraries = new Mock<IMediaLibraryProvider>();
            libraries.Setup(x => x.CreateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IMediaLibrary>());

            var requestServices = new ServiceCollection().AddSingleton(Mock.Of<IAuthenticationService>()).BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = requestServices };

            return new AuthController(store, options, new HubConnections(), libraries.Object, Mock.Of<IScannerService>(), token, NullLogger<AuthController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = http },
            };
        }

        private static int? Code(IActionResult result) => (result as ObjectResult)?.StatusCode ?? (result as StatusCodeResult)?.StatusCode;

        [Fact]
        public async Task EmptyStore_RefusesSetupWithoutOrWithAWrongToken_AndAcceptsTheRealOneOnce()
        {
            var data = Data("data");
            var options = Options(data, enabled: true);
            var store = new UserStore(options, NullLogger<UserStore>.Instance);

            var token = new SetupToken(store, options, NullLogger<SetupToken>.Instance);
            await token.StartAsync(default);

            // The token was made and written where only the operator can read it.
            var file = Path.Combine(data, "setup.token");
            Assert.True(token.Required);
            Assert.True(File.Exists(file));
            var secret = File.ReadAllText(file).Trim();

            // No token, and a wrong token, are refused and create no user.
            Assert.Equal(401, Code(await Auth(store, options, token).Setup(new AuthController.Credentials("intruder", "Intruder-password-1"))));
            Assert.Equal(401, Code(await Auth(store, options, token).Setup(new AuthController.Credentials("intruder", "Intruder-password-1", Token: "wrong"))));
            Assert.False(store.Any);

            // The real token is accepted and the admin is created.
            var ok = await Auth(store, options, token).Setup(new AuthController.Credentials("owner", "Owner-password-1", Token: secret));
            Assert.Equal(200, Code(ok));
            Assert.True(store.Any);
            Assert.Equal(UserRoles.Admin, store.Find("owner")!.Role);

            // Used up: forgotten, its file gone, and setup now closed because the store isn't empty.
            Assert.False(token.Required);
            Assert.False(File.Exists(file));
            Assert.Equal(409, Code(await Auth(store, options, token).Setup(new AuthController.Credentials("intruder", "Intruder-password-1", Token: secret))));
        }

        [Fact]
        public async Task ARelocatedEmptyStore_StaysClosedWithoutTheNewToken()
        {
            // An instance that had an admin, then opened an empty store at a new path (a lost or moved
            // data directory). A new token is made there; the anonymous caller doesn't have it.
            var options = Options(Data("elsewhere"), enabled: true);
            var store = new UserStore(options, NullLogger<UserStore>.Instance);

            var token = new SetupToken(store, options, NullLogger<SetupToken>.Instance);
            await token.StartAsync(default);

            Assert.True(token.Required);
            Assert.Equal(401, Code(await Auth(store, options, token).Setup(new AuthController.Credentials("intruder", "Intruder-password-1"))));
            Assert.False(store.Any);
        }

        [Fact]
        public async Task WithAuthenticationDisabled_NoTokenIsMade()
        {
            var data = Data("public");
            var options = Options(data, enabled: false);
            var store = new UserStore(options, NullLogger<UserStore>.Instance);

            var token = new SetupToken(store, options, NullLogger<SetupToken>.Instance);
            await token.StartAsync(default);

            Assert.False(token.Required);
            Assert.False(File.Exists(Path.Combine(data, "setup.token")));
        }
    }
}
