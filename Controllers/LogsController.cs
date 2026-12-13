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

using Arcadeia.Providers;
using Arcadeia.Security;
using Arcadeia.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Threading.Channels;

// For more information on enabling MVC for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   [Microsoft.AspNetCore.Authorization.Authorize(Policy = Security.Access.Admin)]
   public partial class LogsController(IConfiguration configuration, ILogger<LogsController> logger, StreamingLoggerProvider provider, IOptionsMonitor<Settings> settings, Users.IUserStore users) : Controller
   {
      private readonly StreamingLoggerProvider provider = provider;
      private readonly IConfigurationRoot configuration = (IConfigurationRoot)configuration;
      private readonly ILogger<LogsController> logger = logger;
      private readonly IOptionsMonitor<Settings> settings = settings;
      private readonly Users.IUserStore users = users;

      private static async Task WriteAsync(HttpResponse response, string text)
      {
         await response.WriteAsync(text);
         await response.Body.FlushAsync();
      }

      private static async Task LogAsync(HttpResponse response, string message)
      {
         foreach (var line in message.Split('\n'))
         {
            await WriteAsync(response, $"data: {line.TrimEnd('\r')}\n");
         }
         await WriteAsync(response, "\n");
      }

      // GET: /api/logs
      [HttpGet]
      public async Task Get()
      {
         Response.ContentType = "text/event-stream";

         // The Admin policy is checked once, when the request starts. This stream outlives that check,
         // so it re-checks before every line it writes: it ends when the account behind the cookie
         // stops being an enabled admin with the stamp the cookie was issued for (demoted, disabled,
         // deleted or its password reset), as the user's SignalR connections already do. When
         // authentication is off there is no account to check.
         var id = User.Id();
         var stamp = User.FindFirst(Access.Stamp)?.Value;
         bool enabled = settings.CurrentValue.Security.Authentication.Enabled;
         bool Allowed() => !enabled || (id is not null && users.Get(id) is { Disabled: false, IsAdmin: true } user && user.Stamp == stamp);

         // Send the last 500 logs first
         foreach (var message in provider.GetRecentMessages())
         {
            await LogAsync(Response, message);
         }

         // Buffer log lines on a bounded channel and write them from this request's own loop. The
         // logging threads only enqueue (a synchronous, non-throwing TryWrite); they never write to
         // the response. The previous handler was an async void that wrote to the response from the
         // logging thread, so several threads wrote at once and an exception thrown there (nothing
         // awaited it) ended the whole process. The handler is also removed when the request ends.
         var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(1000)
         {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
         });

         void OnLog(string message) => channel.Writer.TryWrite(message);

         provider.OnLog += OnLog;

         try
         {
            await foreach (var message in channel.Reader.ReadAllAsync(HttpContext.RequestAborted))
            {
               if (!Allowed()) break;

               await LogAsync(Response, message);
            }
         }
         catch (OperationCanceledException)
         {
            // The client disconnected; end quietly.
         }
         finally
         {
            provider.OnLog -= OnLog;
         }
      }
   }
}

