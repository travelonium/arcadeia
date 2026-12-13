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

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SolrNet;

namespace Arcadeia.Solr
{
   public interface ISolrIndexService<T>
   {
      /// <summary>The name of the core this is the index of.</summary>
      string Core { get; }

      /// <summary>The full address of the core.</summary>
      string URL { get; }

      SolrQueryResults<T> Get(ISolrQuery query, ICollection<SortOrder> orders);
      SolrQueryResults<T> Get(string field, string value);
      SolrQueryResults<T> Get(ISolrQuery query);
      SolrQueryResults<T> Get(string query);

      /// <summary>
      /// The documents of a query with some of their fields alone, which is for the going through
      /// of a great many of them. They're not whole, and so are never to be added or updated.
      /// </summary>
      SolrQueryResults<T> Get(string query, ICollection<string> fields);

      /// <summary>How many documents have a value in a field, without any of them being read.</summary>
      long Count(string field, string value);

      bool Add(T document);
      bool Update(T document);
      bool Update(IEnumerable<T> documents);
      bool Delete(T document);

      /// <summary>Deletes the document of an id, which is all that's to be known of it.</summary>
      bool Delete(string id);

      /// <summary>
      /// Deletes the documents of a folder and of all there is in it, which are left where they
      /// are on the disk. It's for a folder that's no longer of the library.
      /// </summary>
      bool DeleteUnder(string folder);

      /// <summary>Deletes what's at a path, be it a file or a folder with all there is in it.</summary>
      bool DeleteAt(string path);
      bool Clear();
      bool ClearHistory();

      Task<bool> Ping();

      /// <summary>The version of the Solr server, or null when it doesn't tell.</summary>
      Task<string?> Version();
      Task<bool> AddFieldType(string name, Dictionary<string, object> definition);
      Task<bool> FieldTypeExistsAsync(string name);
      Task<bool> AddField(string name, Dictionary<string, object> definition);
      Task<bool> FieldExistsAsync(string name);

      void Initialize();
   }
}
