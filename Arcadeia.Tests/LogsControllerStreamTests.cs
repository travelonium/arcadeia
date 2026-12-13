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
using Moq;
using System.Text;
using System.Security.Claims;
using Arcadeia.Providers;
using Arcadeia.Security;
using Arcadeia.Configuration;
using Arcadeia.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Arcadeia.Tests
{
    // The log stream must write from the request's own loop and end when the client goes away. The
    // previous handler awaited a completion source that was never set, so the request only ended
    // when the connection dropped, and it wrote to the response from the logging threads. It must
    // also end when the admin behind the cookie stops being an enabled admin with the issued stamp.
    public class LogsControllerStreamTests
    {
        private static LogsController NewController(StreamingLoggerProvider provider, HttpContext context,
            Users.IUserStore? users = null, bool authentication = false)
        {
            var settings = Activator.CreateInstance<Settings>();
            settings.Security = new SecuritySettings
            {
                Library = new SecurityLibrarySettings { ReadOnly = false },
                Settings = new SecuritySettingsSettings { ReadOnly = false },
                Authentication = new SecurityAuthenticationSettings { Enabled = authentication },
            };
            var monitor = new Mock<IOptionsMonitor<Settings>>();
            monitor.Setup(m => m.CurrentValue).Returns(settings);

            var controller = new LogsController(new ConfigurationBuilder().Build(), NullLogger<LogsController>.Instance, provider,
                monitor.Object, users ?? Mock.Of<Users.IUserStore>())
            {
                ControllerContext = new ControllerContext { HttpContext = context }
            };
            return controller;
        }

        private static ClaimsPrincipal Principal(string id, string stamp) => new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, id), new Claim(Access.Stamp, stamp)], "test"));

        private static Users.User Admin(string id, string stamp, string role) => new()
        {
            Id = id, Username = id, PasswordHash = "x", Role = role, Stamp = stamp,
        };

        private static string Body(HttpContext context) => Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

        [Fact]
        public async Task Get_WritesTheRecentLines_AndEndsWhenTheRequestIsAborted()
        {
            var provider = new StreamingLoggerProvider();
            provider.CreateLogger("cat").LogInformation("recent-line");

            using var cts = new CancellationTokenSource();
            var context = new DefaultHttpContext { RequestAborted = cts.Token };
            context.Response.Body = new MemoryStream();

            var task = NewController(provider, context).Get();

            // The old implementation awaited a never-completed task, so this would hang forever;
            // the new one ends promptly when the request is aborted.
            cts.Cancel();
            await task.WaitAsync(TimeSpan.FromSeconds(5));

            var body = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
            Assert.Contains("recent-line", body);

            // The handler was removed on the way out, so a later log line reaches no response writer.
            var exception = Record.Exception(() => provider.CreateLogger("cat").LogInformation("after-line"));
            Assert.Null(exception);
        }

        [Fact]
        public async Task Get_EndsTheStream_ForACallerNoLongerAnEnabledAdminWithTheStamp()
        {
            var provider = new StreamingLoggerProvider();
            var context = new DefaultHttpContext { User = Principal("admin1", "s1") };
            context.Response.Body = new MemoryStream();

            // The cookie's stamp (s1) no longer matches the account's, as after a role change, a
            // password reset or re-enabling: the stream serves nothing further and ends on its own.
            var users = new Mock<Users.IUserStore>();
            users.Setup(m => m.Get("admin1")).Returns(() => Admin("admin1", "s2", Users.UserRoles.Admin));

            var task = NewController(provider, context, users.Object, authentication: true).Get();

            provider.CreateLogger("cat").LogInformation("secret-line");

            // No client disconnect: the re-check reads the line, finds the caller no longer current,
            // and ends the stream, so the task completes.
            await task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.DoesNotContain("secret-line", Body(context));
        }
    }
}
