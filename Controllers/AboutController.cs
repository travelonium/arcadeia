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

using System.Reflection;
using Arcadeia.Solr;
using Arcadeia.Services;
using Arcadeia.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Runtime.InteropServices;

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   public class AboutController(ILogger<AboutController> logger, IOptionsMonitor<Settings> settings, IComponentService components) : Controller
   {
      private static readonly Assembly assembly = typeof(AboutController).Assembly;

      // GET: /api/about
      [HttpGet]
      [Produces("application/json")]
      public async Task<IActionResult> Get()
      {
         // the informational version looks like 1.1.0 or 1.1.1-alpha.0.4 followed by +<commit hash>
         var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
         var (version, commit) = informationalVersion.Split('+', 2) switch
         {
            [var v, var c] => (v, c),
            [var v] => (v, null),
            _ => (null, null),
         };

         var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(x => x.Key, x => x.Value);

         var tools = components.Versions();
         var solr = SolrVersion();

         var versions = new Dictionary<string, string?>(await tools) { ["Apache Solr"] = await solr };

         return Ok(new
         {
            Name = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product,
            Version = version,
            Commit = commit,
            CommitDate = metadata.GetValueOrDefault("CommitDate"),
            Copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright,
            License = "AGPL-3.0-or-later",
            Repository = metadata.GetValueOrDefault("RepositoryUrl"),
            Runtime = RuntimeInformation.FrameworkDescription,
            OperatingSystem = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            Components = versions,
            Libraries = Libraries(),
         });
      }

      // GET: /api/about/updates
      /// <summary>
      /// The newer versions there are of the components, which are looked for where they're
      /// published, apart from the rest for it to be told when they can't be reached.
      /// </summary>
      [HttpGet]
      [Route("updates")]
      [Produces("application/json")]
      public async Task<IActionResult> Updates()
      {
         return Ok(await components.Updates());
      }

      // POST: /api/about/updates/{name}
      /// <summary>
      /// Starts updating a component to its latest version. Nothing but its name is taken, so
      /// what's downloaded, and where from, isn't for whoever asks to say.
      /// </summary>
      [HttpPost]
      [Route("updates/{name}")]
      [Produces("application/json")]
      [Microsoft.AspNetCore.Authorization.Authorize(Policy = Security.Access.Admin)]
      public IActionResult Update(string name)
      {
         if (settings.CurrentValue.Security.Settings.ReadOnly)
         {
            return StatusCode(401, new { message = "The settings are read-only." });
         }

         return components.Update(name) switch
         {
            ComponentService.Start.Started => Accepted(),
            ComponentService.Start.Busy => Conflict(new { message = "Another component is being updated." }),
            ComponentService.Start.NotUpdatable => BadRequest(new { message = $"{name} can't be updated in here." }),
            _ => NotFound(new { message = $"There's no component named {name}." }),
         };
      }

      /// <summary>
      /// The versions of the libraries the application is built on, by the names they're listed by.
      /// </summary>
      public static Dictionary<string, string?> Libraries() => new()
      {
         [".NET & ASP.NET Core"] = Environment.Version.ToString(),
         ["SolrNet"] = LibraryVersion(typeof(SolrNet.ISolrOperations<>)),
         ["Magick.NET"] = LibraryVersion(typeof(ImageMagick.MagickNET)),
         ["ImageMagick"] = NativeVersion(() => ImageMagick.MagickNET.ImageMagickVersion),
         ["Microsoft.Data.Sqlite"] = LibraryVersion(typeof(SqliteConnection)),
         ["SQLite"] = NativeVersion(() => { using var connection = new SqliteConnection(); return connection.ServerVersion; }),
         ["MessagePack for C#"] = LibraryVersion(typeof(MessagePack.MessagePackSerializer)),
      };

      // the version of the package a type is of, which its assembly has ahead of the +<commit hash>
      private static string? LibraryVersion(Type type)
      {
         var library = type.Assembly;
         var informationalVersion = library.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

         return informationalVersion?.Split('+', 2)[0] ?? library.GetName().Version?.ToString();
      }

      // a native library tells its version itself, unless it has failed to load
      private static string? NativeVersion(Func<string> version)
      {
         try
         {
            return Tools.ParseVersion(version());
         }
         catch (Exception)
         {
            return null;
         }
      }

      private async Task<string?> SolrVersion()
      {
         try
         {
            // asked for in here as it throws with the Solr settings in disorder, which is no reason to fail
            var solr = HttpContext.RequestServices.GetRequiredService<IMediaLibraryProvider>().Default.Index;

            return await solr.Version();
         }
         catch (Exception e)
         {
            logger.LogDebug("Solr Version Check Failed, Because: {Message}", e.Message);
            return null;
         }
      }
   }
}
