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

namespace Arcadeia.Solr
{
   /// <summary>
   /// Works out the addresses of the Solr server and its cores from the Solr.URL setting, which
   /// may be a full URL, a path such as /solr/Library or the bare name of a core.
   /// </summary>
   public static class SolrEndpoint
   {
      /// <summary>The full URL of the core the setting names.</summary>
      public static string Resolve(string? url)
      {
         if (string.IsNullOrEmpty(url)) throw new ArgumentException("The Solr URL is either null or empty.");

         if (url.StartsWith("http://") || url.StartsWith("https://")) return url.TrimEnd('/');

         string? runningInContainer = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER");

         // Solr is reached by its service name from inside a container and on its own port otherwise
         var server = string.Equals(runningInContainer, "true", StringComparison.OrdinalIgnoreCase) ? "http://solr:8983" : "http://localhost:8983";

         url = url.TrimEnd('/');

         if (url.StartsWith("/solr/")) return server + url;
         if (url.StartsWith("solr/")) return $"{server}/{url}";
         if (url.StartsWith('/')) return $"{server}/solr{url}";

         return $"{server}/solr/{url}";
      }

      /// <summary>The name of the core the setting names.</summary>
      public static string Core(string? url)
      {
         var resolved = Resolve(url);

         return resolved[(resolved.LastIndexOf('/') + 1)..];
      }

      /// <summary>The URL all the cores are under, such as http://solr:8983/solr.</summary>
      public static string Server(string? url)
      {
         var resolved = Resolve(url);

         return resolved[..resolved.LastIndexOf('/')];
      }

      /// <summary>The full URL of another core of the same server.</summary>
      public static string For(string? url, string core)
      {
         return $"{Server(url)}/{Uri.EscapeDataString(core)}";
      }
   }
}
