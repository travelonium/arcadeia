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

using Arcadeia.Services;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Arcadeia.Security;

// For more information on enabling MVC for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

namespace Arcadeia.Controllers
{
   [ApiController]
   [Route("api/[controller]")]
   public partial class SettingsController : Controller
   {
      private readonly IConfigurationRoot configuration;
      private readonly CancellationToken cancellationToken;
      private readonly IScannerService scannerService;
      private readonly ILogger<SettingsController> logger;
      private readonly IOptionsMonitor<Settings> settings;
      private readonly IFileSystemService fileSystemService;
      private static Lazy<string[]> hardwareAccelerators = new();
      private static Lazy<Codecs?> codecs = new();

      [GeneratedRegex(@"^([\w]+)$", RegexOptions.Multiline)]
      private static partial Regex HardwareAcceleratorsRegex();

      /// <summary>
      /// Forgets what FFmpeg has told of its hardware acceleration and its codecs, which it's
      /// asked for again as it's another FFmpeg that's run.
      /// </summary>
      public static void Reset()
      {
         hardwareAccelerators = new();
         codecs = new();
      }

      private readonly string[] _whitelist =
      [
         "Thumbnails",
         "Streaming",
         "SupportedExtensions",
         "FFmpeg",
         "Transcription",
         "YtDlp",
         "Solr",
         "Scanner",
         "Mounts",
         "Security",
         "Logging"
      ];

      /// <summary>
      /// The settings that can be changed in here. Where the index is isn't one of them: it's
      /// set where the instance is deployed and never by a client.
      /// </summary>
      private string[] Writable => [.. _whitelist.Except(["Solr"])];

      /// <summary>
      /// Where the index and the user database live is set where the instance is deployed, never by
      /// a client. Changing Thumbnails:Database would make the application open a different, perhaps
      /// empty, user store at the next start and so reopen the first-admin setup to anyone who
      /// reaches it, and leave the restrictions and the session keys at the old place behind.
      /// </summary>
      private static readonly string[] _protected = ["Thumbnails:Database"];

      /// <summary>
      /// Whether the users are to sign in is set in the settings file alone, so no request may touch
      /// any key under Security:Authentication, whatever its value, case, or spelling.
      /// </summary>
      private static readonly string[] _forbidden = ["Security:Authentication"];

      /// <summary>
      /// The protected configuration keys the request may not set. A key is matched whatever its case
      /// and whether it's nested or written with a colon inside one key, because the configuration
      /// reads them all the same way. A key under a <paramref name="forbidden"/> prefix is refused
      /// whatever its value; a key under a <paramref name="changeable"/> prefix is refused only when it
      /// would change the current value (so reading the settings and saving them back is harmless), and
      /// a null that would clear the current value counts as a change.
      /// </summary>
      internal static IReadOnlyList<string> ProtectedKeyChanges(JsonObject configuration, IConfiguration current, IEnumerable<string> changeable, IEnumerable<string> forbidden)
      {
         var flagged = new List<string>();

         // A guarded leaf (changeable or forbidden) lives under a section. The post is merged key by
         // key, but a non-object value -- null, a scalar or an array (an empty array included, which
         // the flatten below yields nothing for) -- replaces whatever it lands on. So a non-object at
         // the leaf or at any ancestor of it clears the leaf without the flatten ever naming its key.
         // An object is merged into an object, so descending through objects is safe down to the
         // prefix; below it, see the empty-container check. Flag the leaf here.
         foreach (var prefix in changeable.Concat(forbidden))
         {
            var parts = prefix.Split(':');
            JsonNode? node = configuration;

            for (var index = 0; index < parts.Length; index++)
            {
               if (node is not JsonObject section) break;

               var property = section.FirstOrDefault(pair => string.Equals(pair.Key, parts[index], StringComparison.OrdinalIgnoreCase));

               if (property.Key is null) break;             // the post doesn't touch this path

               if (property.Value is not JsonObject)         // present, but not an object: it replaces (clears) this node
               {
                  flagged.Add(prefix);

                  break;
               }

               node = property.Value;

               // The whole prefix is present as objects: an empty object or array anywhere below it
               // flattens to no key, yet it replaces a value it lands on (an object is merged only
               // into an object), so it would clear a guarded leaf unseen. Flag it here.
               if (index == parts.Length - 1 && HasEmptyContainer(node))
               {
                  flagged.Add(prefix);
               }
            }
         }

         foreach (var (key, value) in Flatten(configuration))
         {
            bool Matches(string prefix) => key.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                           key.StartsWith(prefix + ":", StringComparison.OrdinalIgnoreCase);

            if (forbidden.Any(Matches))
            {
               flagged.Add(key);

               continue;
            }

            if (changeable.Any(Matches) && (value is null || !string.Equals(current[key], value.ToString(), StringComparison.Ordinal)))
            {
               flagged.Add(key);
            }
         }

         return flagged;
      }

      /// <summary>Whether any key, at any depth, carries a ':' that the configuration would read as a
      /// path separator, which would smuggle a nested key past the checks above.</summary>
      private static bool HasPathSeparatorKey(JsonNode? node) => node switch
      {
         JsonObject jsonObject => jsonObject.Any(property => property.Key.Contains(':') || HasPathSeparatorKey(property.Value)),
         JsonArray jsonArray => jsonArray.Any(HasPathSeparatorKey),
         _ => false,
      };

      /// <summary>Whether there's an empty object or array at any depth below a node, which the
      /// flatten yields no key for.</summary>
      private static bool HasEmptyContainer(JsonNode? node) => node switch
      {
         JsonObject jsonObject => jsonObject.Any(property => property.Value is JsonObject { Count: 0 } or JsonArray { Count: 0 } || HasEmptyContainer(property.Value)),
         JsonArray jsonArray => jsonArray.Any(item => item is JsonObject { Count: 0 } or JsonArray { Count: 0 } || HasEmptyContainer(item)),
         _ => false,
      };

      /// <summary>Flattens a settings object to colon-delimited configuration keys, as the configuration reads them.</summary>
      private static IEnumerable<(string Key, JsonValue? Value)> Flatten(JsonNode? node, string prefix = "")
      {
         switch (node)
         {
            case JsonObject jsonObject:
               foreach (var property in jsonObject)
               {
                  var key = string.IsNullOrEmpty(prefix) ? property.Key : prefix + ":" + property.Key;

                  foreach (var pair in Flatten(property.Value, key)) yield return pair;
               }
               break;

            case JsonArray jsonArray:
               for (var index = 0; index < jsonArray.Count; index++)
               {
                  foreach (var pair in Flatten(jsonArray[index], prefix + ":" + index)) yield return pair;
               }
               break;

            case JsonValue jsonValue:
               yield return (prefix, jsonValue);
               break;

            case null:
               yield return (prefix, null);
               break;
         }
      }

      /// <summary>What's left of each section for a user who isn't an admin, the rest being told to nobody else.</summary>
      private static readonly Dictionary<string, string[]?> _unprivileged = new()
      {
         ["Thumbnails"] = ["Video", "Photo", "Audio"],
         ["Streaming"] = null,
         ["SupportedExtensions"] = null,
         ["Transcription"] = ["Enabled", "Language"],
         ["Scanner"] = [],
         ["Security"] = null,
         ["Solr"] = null,
         ["Library"] = null,
      };

      public SettingsController(IConfiguration configuration,
                                              IScannerService scannerService,
                                              ILogger<SettingsController> logger,
                                              IOptionsMonitor<Settings> settings,
                                              IFileSystemService fileSystemService,
                                              IHostApplicationLifetime applicationLifetime)
      {
         this.scannerService = scannerService;
         this.logger = logger;
         this.settings = settings;
         this.fileSystemService = fileSystemService;
         this.configuration = (IConfigurationRoot)configuration;
         cancellationToken = applicationLifetime.ApplicationStopping;
         if (!hardwareAccelerators.IsValueCreated) hardwareAccelerators = new Lazy<string[]>([.. HardwareAccelerators()]);
         if (!codecs.IsValueCreated) codecs = new Lazy<Codecs?>(Codecs());
      }

      // GET: /api/settings
      [HttpGet]
      [Produces("application/json")]
      public async Task<IActionResult> Get()
      {
         // Manually reload the configuration to ensure that recent changes are reflected
         await Task.Run(() => configuration.Reload());

         var json = (await Task.Run(() => configuration.ToJson(_whitelist))) as JsonObject;

         // The users who aren't admins are told only what the UI needs of the settings. On a public
         // instance they're told whole as ever, but for the passwords of the mounts.
         bool privileged = !settings.CurrentValue.Security.Authentication.Enabled || User.IsInRole(Users.UserRoles.Admin);

         if (json is not null)
         {
            // The index is searched through the application alone, wherever it is
            json["Solr"] = new JsonObject { ["URL"] = SolrController.Path };

            if (!privileged) Redact(json);
         }

         if (json is not null && privileged)
         {
            json["System"] = new JsonObject
            {
               // Add the number of logical processors
               ["ProcessorCount"] = Environment.ProcessorCount,

               ["FFmpeg"] = new JsonObject
               {
                  // Add supported hardware acceleration methods
                  ["HardwareAcceleration"] = JsonNode.Parse(JsonSerializer.Serialize(hardwareAccelerators.Value)),

                  // Add the supported codecs
                  ["Codecs"] = JsonNode.Parse(JsonSerializer.Serialize(codecs.Value)),
               },

               ["Transcription"] = new JsonObject
               {
                  // Add the Whisper models already downloaded to disk. Computed fresh on every
                  // request (unlike HardwareAcceleration/Codecs above) since a new model can appear
                  // at any time via the on-demand download in VideoFile.EnsureModelDownloaded.
                  ["Models"] = JsonNode.Parse(JsonSerializer.Serialize(AvailableModels())),
               },
            };
         }

         if (json is not null)
         {
            // Add an Available key for each mount. Note: an empty Mounts list is indistinguishable
            // from an empty object once round-tripped through IConfiguration, so a plain `as` cast
            // (rather than AsArray(), which throws on the wrong node type) is used here.
            var mounts = json["Mounts"] as JsonArray;
            if (mounts is not null)
            {
               foreach (var item in mounts.OfType<JsonObject>())
               {
                  try
                  {
                     // The passwords in the options are never told, see MountOptions. The mask is
                     // applied to the item's own option text, whatever the case of its keys and
                     // whichever configuration source they came from, so an upper- or lower-case
                     // 'Options' key can't carry a password through unmasked.
                     foreach (var key in item.Select(x => x.Key)
                                             .Where(k => string.Equals(k, "Options", StringComparison.OrdinalIgnoreCase))
                                             .ToList())
                     {
                        item[key] = MountOptions.Masked(item[key]?.ToString());
                     }

                     var folder = item.FirstOrDefault(x => string.Equals(x.Key, "Folder", StringComparison.OrdinalIgnoreCase)).Value?.ToString();
                     var fileSystemMount = fileSystemService.Mounts.FirstOrDefault(x => x.Folder == folder);
                     if (fileSystemMount is not null)
                     {
                        item["Error"] = fileSystemMount.Error;
                        item["Available"] = fileSystemMount.Available;
                     }
                  }
                  catch (Exception)
                  {
                     continue;
                  }
               }
            }

            // What of the disk the library of whoever asks is, for the UI to offer what's theirs to do
            var folders = HttpContext.RequestServices.GetRequiredService<IMediaLibrary>().Folders;

            json["Library"] = new JsonObject
            {
               ["Home"] = folders.Home,
               ["Folders"] = new JsonArray([.. folders.All.Select(folder => (JsonNode)JsonValue.Create(folder))]),
               // Whether all of it may be changed, or the home alone
               ["Restricted"] = !User.IsPrivileged(settings.CurrentValue) && settings.CurrentValue.Security.Authentication.Enabled,
            };

            // Add Scanning and Cleaning keys to Scanner
            var scanner = json["Scanner"];
            if (scanner is not null)
            {
               scanner["Scanning"] = scannerService.Scanning;
               scanner["Cleaning"] = scannerService.Cleaning;
            }
         }
         else
         {
            return StatusCode(500, new { message = "Failed to parse the configuration." });
         }

         return Ok(json);
      }

      // POST: /api/settings/scanner/scan
      [HttpPost]
      [Route("scanner/scan")]
      [Produces("application/json")]
      public IActionResult Scan([FromQuery] string? path = null)
      {
         if (settings.CurrentValue.Security.Library.ReadOnly)
         {
            return StatusCode(401, new { message = "The library is read-only." });
         }

         var library = HttpContext.RequestServices.GetRequiredService<IMediaLibrary>();

         if (string.IsNullOrEmpty(path))
         {
            scannerService.QueueScan(library);
         }
         else if (!scannerService.QueueScan(library, path))
         {
            // A folder alone, which is to be one that's scanned or in one
            return BadRequest(new { message = "The folder isn't in one of the folders that are scanned." });
         }

         return Ok();
      }

      // POST: /api/settings/scanner/cleanup
      [HttpPost]
      [Route("scanner/cleanup")]
      [Produces("application/json")]
      [Authorize(Policy = Access.Admin)]
      public IActionResult Cleanup()
      {
         if (settings.CurrentValue.Security.Library.ReadOnly)
         {
            return StatusCode(401, new { message = "The library is read-only." });
         }

         scannerService.QueueCleanup();

         return Ok();
      }

      // POST: /api/settings
      [HttpPost]
      [Produces("application/json")]
      [Consumes("application/json")]
      [Authorize(Policy = Access.Admin)]
      public async Task<IActionResult> Post([FromBody] JsonObject configuration)
      {
         if (settings.CurrentValue.Security.Settings.ReadOnly)
         {
            return StatusCode(401, new { message = "The settings are read-only." });
         }

         try
         {
            // A ':' in a key would be read as a path separator and could smuggle a nested key, such as
            // "Authentication:Enabled", past the checks below. Keys are always sent nested, never flat.
            if (HasPathSeparatorKey(configuration))
            {
               return BadRequest(new { message = "The keys in the request may not contain a ':'." });
            }

            // Validate top-level keys against the allowed list
            var invalidKeys = configuration.Select(x => x.Key).Except(Writable).ToList();

            // Whether the users are to sign in is set in the settings file alone; where the index and
            // the user store live is never moved through here. Both are refused however the key is
            // written, nested or cased; for the latter a value equal to the current one is left alone
            // so reading the settings and saving them back is harmless.
            invalidKeys.AddRange(ProtectedKeyChanges(configuration, this.configuration, _protected, _forbidden));

            if (invalidKeys.Count != 0)
            {
               return BadRequest(new
               {
                  message = "One or more of the keys in the request are either invalid or non-updatable.",
                  detail = invalidKeys
               });
            }

            // Get the configuration root and the writable provider
            if (this.configuration is not IConfigurationRoot configurationRoot)
            {
               return StatusCode(500, new { message = "Configuration root is not accessible." });
            }

            // Select the appsettings.{environment}.json configuration file
            var provider = configurationRoot.Providers.OfType<WritableJsonConfigurationProvider>()
                                                      .Where(provider => provider?.Source?.Path != null && System.IO.File.Exists(provider.Source.Path))
                                                      .LastOrDefault();

            if (provider == null)
            {
               return StatusCode(500, new { message = "No writable JSON configuration providers are available." });
            }

            // A masked password stands for the one that's stored. Keys are resolved whatever their
            // case, to match how the mask is applied when the settings are read.
            if (configuration["Mounts"] is JsonArray mounts)
            {
               foreach (var mount in mounts.OfType<JsonObject>())
               {
                  string? Value(string name) => mount.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value?.ToString();

                  var stored = settings.CurrentValue.Mounts.FirstOrDefault(x => x.Folder == Value("Folder") && x.Device == Value("Device"));

                  foreach (var key in mount.Select(x => x.Key)
                                           .Where(k => string.Equals(k, "Options", StringComparison.OrdinalIgnoreCase))
                                           .ToList())
                  {
                     if (mount[key]?.ToString() is string options) mount[key] = MountOptions.Restored(options, stored?.Options);
                  }
               }
            }

            // Save the changes to the appropriate file
            provider.Update(configuration);

            // Manually reload the configuration to ensure that recent changes are reflected
            await Task.Run(() => this.configuration.Reload());

            // Restart the _scannerService if any changes have been made to the Scanner.
            if (configuration.ContainsKey("Scanner"))
            {
               await scannerService.RestartAsync(cancellationToken);
            }

            // Restart the FileSystemService if any changes have been made to the Mounts.
            if (configuration.ContainsKey("Mounts"))
            {
               await fileSystemService.RestartAsync(cancellationToken);
            }

            return Ok();
         }
         catch (Exception ex)
         {
            logger.LogError(ex, "Error Updating Settings, Because: {}", ex.Message);

            return StatusCode(500, new { message = "An error occurred while updating the settings.", error = ex.Message });
         }
      }

      /// <summary>Removes from the settings what's told to the admins alone.</summary>
      private static void Redact(JsonObject json)
      {
         foreach (var section in json.Select(x => x.Key).ToList())
         {
            if (!_unprivileged.TryGetValue(section, out var keys))
            {
               json.Remove(section);
            }
            else if (keys is not null && json[section] is JsonObject values)
            {
               foreach (var key in values.Select(x => x.Key).Except(keys).ToList()) values.Remove(key);
            }
         }
      }

      private Codecs? Codecs()
      {
         string executable = Tools.Executable(settings.CurrentValue.FFmpeg.Path, "ffmpeg");

         string[] arguments =
         [
            "-encoders"
         ];

         var encoders = VideoFile.FFmpeg(executable, arguments, settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, logger);

         arguments =
         [
            "-decoders"
         ];

         var decoders = VideoFile.FFmpeg(executable, arguments, settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, logger);

         if (encoders is not null && decoders is not null)
         {
            return new Codecs(System.Text.Encoding.UTF8.GetString(encoders), System.Text.Encoding.UTF8.GetString(decoders));
         }

         return null;
      }

      private IEnumerable<string> AvailableModels()
      {
         string? directory = System.IO.Path.GetDirectoryName(settings.CurrentValue.Transcription.Model);

         if (string.IsNullOrEmpty(directory) || !System.IO.Directory.Exists(directory)) return [];

         return System.IO.Directory.GetFiles(directory, "ggml-*.bin")
                                    .Select(System.IO.Path.GetFileName)
                                    .Where(name => !string.IsNullOrEmpty(name))!;
      }

      private IEnumerable<string> HardwareAccelerators()
      {
         string executable = Tools.Executable(settings.CurrentValue.FFmpeg.Path, "ffmpeg");

         string[] arguments =
         [
            "-hwaccels"
         ];

         var result = VideoFile.FFmpeg(executable, arguments, settings.CurrentValue.FFmpeg.TimeoutMilliseconds, true, logger);

         if (result != null)
         {
            return HardwareAcceleratorsRegex().Matches(System.Text.Encoding.UTF8.GetString(result))
                                              .Select(x => x.Groups[1].Value.Trim());
         }

         return [];
      }
   }
}

