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

using System.Collections.Concurrent;
using Arcadeia.Configuration;
using Microsoft.Extensions.Options;
using SolrNet;
using SolrNet.Impl;

namespace Arcadeia.Solr
{
   public interface ISolrIndexFactory
   {
      /// <summary>The name of the core of the Solr.URL setting, which is the one there was before the users.</summary>
      string DefaultCore { get; }

      /// <summary>The index service of a core, which is made once and kept.</summary>
      ISolrIndexService<Models.MediaContainer> For(string core);
   }

   /// <summary>
   /// Makes the index service of each core. SolrNet is registered with the one address of the
   /// Solr.URL setting, so the operations of any other core are put together in here out of the
   /// same parts, with a connection of their own.
   /// </summary>
   public class SolrIndexFactory(IServiceProvider services, IOptions<Settings> settings) : ISolrIndexFactory
   {
      private readonly ConcurrentDictionary<string, Lazy<ISolrIndexService<Models.MediaContainer>>> _indexes = new(StringComparer.Ordinal);

      private readonly string _url = settings.Value.Solr.URL;

      public string DefaultCore => SolrEndpoint.Core(_url);

      public ISolrIndexService<Models.MediaContainer> For(string core)
      {
         return _indexes.GetOrAdd(core, name => new Lazy<ISolrIndexService<Models.MediaContainer>>(() => Create(name))).Value;
      }

      private ISolrIndexService<Models.MediaContainer> Create(string core)
      {
         var url = SolrEndpoint.For(_url, core);

         // Everything that holds the connection is given it by hand: left to the container, it
         // would be the one of the default core.
         var connection = new AutoSolrConnection(url);
         var executer = ActivatorUtilities.CreateInstance<SolrQueryExecuter<Models.MediaContainer>>(services, connection);
         var basic = ActivatorUtilities.CreateInstance<SolrBasicServer<Models.MediaContainer>>(services, connection, executer);
         var operations = ActivatorUtilities.CreateInstance<SolrServer<Models.MediaContainer>>(services, basic);

         return ActivatorUtilities.CreateInstance<SolrIndexService<Models.MediaContainer, ISolrOperations<Models.MediaContainer>>>(services, operations, new SolrCore(core, url));
      }
   }

   /// <summary>The name of a core and its full address.</summary>
   public record SolrCore(string Name, string Url);
}
