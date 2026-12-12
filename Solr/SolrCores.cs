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

using System.Text.Json;
using Arcadeia.Configuration;
using Microsoft.Extensions.Options;

namespace Arcadeia.Solr
{
   public interface ISolrCores
   {
      Task<bool> ExistsAsync(string core, CancellationToken cancellationToken = default);

      /// <summary>Creates the core of a user out of the shared configuration, unless it's there already.</summary>
      Task CreateAsync(string core, CancellationToken cancellationToken = default);

      /// <summary>Has a core read its schema anew, which it shares with the other cores of the users.</summary>
      Task ReloadAsync(string core, CancellationToken cancellationToken = default);

      /// <summary>
      /// Removes the core of a user and its index. The default core, which is the library there
      /// was before the users, is never removed.
      /// </summary>
      Task RemoveAsync(string core, CancellationToken cancellationToken = default);
   }

   /// <summary>
   /// Creates and removes the cores of the users through the CoreAdmin API of Solr.
   /// </summary>
   public partial class SolrCores(IHttpClientFactory factory, IOptions<Settings> settings, ILogger<SolrCores> logger) : ISolrCores
   {
      private readonly string _url = settings.Value.Solr.URL;

      private readonly string _configSet = settings.Value.Solr.ConfigSet;

      private string DefaultCore => SolrEndpoint.Core(_url);

      [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9_]{1,64}$")]
      private static partial System.Text.RegularExpressions.Regex Name();

      /// <summary>A name for the core of a new user, which has nothing of the user in it.</summary>
      public static string NewName() => "u_" + Guid.NewGuid().ToString("N")[..16];

      private async Task<JsonDocument> SendAsync(string query, CancellationToken cancellationToken)
      {
         var client = factory.CreateClient();

         using var response = await client.GetAsync($"{SolrEndpoint.Server(_url)}/admin/cores?wt=json&{query}", cancellationToken);

         var body = await response.Content.ReadAsStringAsync(cancellationToken);

         if (!response.IsSuccessStatusCode)
         {
            string? message = null;

            try
            {
               using var error = JsonDocument.Parse(body);
               message = error.RootElement.GetProperty("error").GetProperty("msg").GetString();
            }
            catch (Exception)
            {
            }

            throw new InvalidOperationException(message ?? $"Solr answered {(int)response.StatusCode}.");
         }

         return JsonDocument.Parse(body);
      }

      private static void Validate(string core)
      {
         if (!Name().IsMatch(core)) throw new ArgumentException($"{core} is not a valid name of a core.");
      }

      public async Task<bool> ExistsAsync(string core, CancellationToken cancellationToken = default)
      {
         Validate(core);

         using var status = await SendAsync($"action=STATUS&core={core}", cancellationToken);

         // The status of a core that isn't there is an empty object
         return status.RootElement.TryGetProperty("status", out var cores)
             && cores.TryGetProperty(core, out var entry)
             && entry.ValueKind == JsonValueKind.Object
             && entry.EnumerateObject().Any();
      }

      public async Task CreateAsync(string core, CancellationToken cancellationToken = default)
      {
         Validate(core);

         if (await ExistsAsync(core, cancellationToken)) return;

         try
         {
            using var _ = await SendAsync($"action=CREATE&name={core}&configSet={Uri.EscapeDataString(_configSet)}", cancellationToken);
         }
         catch (InvalidOperationException e) when (e.Message.Contains("configsets", StringComparison.OrdinalIgnoreCase))
         {
            throw new InvalidOperationException($"Solr has no '{_configSet}' configuration to create the cores of the users from. It's put in place by the solr service of the docker-compose.yml that comes with this version, which is to be started anew. ({e.Message})");
         }

         logger.LogInformation("Solr Core Created: {}", core);
      }

      public async Task ReloadAsync(string core, CancellationToken cancellationToken = default)
      {
         Validate(core);

         using var _ = await SendAsync($"action=RELOAD&core={core}", cancellationToken);
      }

      public async Task RemoveAsync(string core, CancellationToken cancellationToken = default)
      {
         Validate(core);

         if (string.Equals(core, DefaultCore, StringComparison.OrdinalIgnoreCase))
         {
            throw new InvalidOperationException("The default core is never removed.");
         }

         if (!await ExistsAsync(core, cancellationToken)) return;

         using var _ = await SendAsync($"action=UNLOAD&core={core}&deleteIndex=true&deleteDataDir=true&deleteInstanceDir=true", cancellationToken);

         logger.LogInformation("Solr Core Removed: {}", core);
      }
   }
}
