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

using SolrNet;
using SolrNet.Exceptions;
using System.Text.Json;
using SolrNet.Commands.Parameters;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;

namespace Arcadeia.Solr
{
   public class SolrIndexService<T, TSolrOperations>(ISolrOperations<T> solr,
                                                     IHttpClientFactory factory,
                                                     IOptionsMonitor<Settings> settings,
                                                     ILogger<SolrIndexService<T, TSolrOperations>> logger,
                                                     SolrCore core) : ISolrIndexService<T>
                                                     where TSolrOperations : ISolrOperations<T>
                                                     where T : Models.MediaContainer
   {
      private readonly TSolrOperations Solr = (TSolrOperations)solr;

      private readonly IOptionsMonitor<Settings> Settings = settings;

      private readonly IHttpClientFactory Factory = factory;

      private readonly ILogger<SolrIndexService<T, TSolrOperations>> Logger = logger;

      private const int VersionTimeoutMilliseconds = 5000;

      private readonly Dictionary<string, Dictionary<string, object>> Types = new()
      {
         {
            "text_ngram", new Dictionary<string, object>
            {
               { "name", "text_ngram" },
               { "class", "solr.TextField" },
               { "positionIncrementGap", "100" },
               { "multiValued", true },
               {
                  "indexAnalyzer", new Dictionary<string, object>
                  {
                     {
                        "tokenizer", new Dictionary<string, object>
                        {
                           { "class", "solr.StandardTokenizerFactory" }
                        }
                     },
                     {
                        "filters", new List<Dictionary<string, object>>
                        {
                           new Dictionary<string, object>
                           {
                              { "class", "solr.StopFilterFactory" },
                              { "words", "stopwords.txt" },
                              { "ignoreCase", "true" }
                           },
                           new Dictionary<string, object>
                           {
                              { "class", "solr.NGramFilterFactory" },
                              { "minGramSize", "1" },
                              { "maxGramSize", "50" }
                           },
                           new Dictionary<string, object>
                           {
                              { "class", "solr.LowerCaseFilterFactory" },
                           }
                        }
                     }
                  }
               },
               {
                  "queryAnalyzer", new Dictionary<string, object>
                  {
                     {
                        "tokenizer", new Dictionary<string, object>
                        {
                           { "class", "solr.StandardTokenizerFactory" }
                        }
                     },
                     {
                        "filters", new List<Dictionary<string, object>>
                        {
                           new Dictionary<string, object>
                           {
                              { "class", "solr.StopFilterFactory" },
                              { "words", "stopwords.txt" },
                              { "ignoreCase", "true" }
                           },
                           new Dictionary<string, object>
                           {
                              { "class", "solr.SynonymGraphFilterFactory" },
                              { "expand", "true" },
                              { "ignoreCase", "true" },
                              { "synonyms", "synonyms.txt" }
                           },
                           new Dictionary<string, object>
                           {
                              { "class", "solr.LowerCaseFilterFactory" },
                           }
                        }
                     }
                  }
               }
            }
         },
         {
            // A point of the earth by its latitude and its longitude, which the schema Solr starts
            // a core with has already and is only added to one that doesn't
            "location", new Dictionary<string, object>
            {
               { "name", "location" },
               { "class", "solr.LatLonPointSpatialField" },
               { "docValues", true },
            }
         }
      };

      private readonly Dictionary<string, Dictionary<string, object>> Fields = new()
      {
         {
            "id", new Dictionary<string, object>
            {
               { "name", "id" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "name", new Dictionary<string, object>
            {
               { "name", "name" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "type", new Dictionary<string, object>
            {
               { "name", "type" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "parent", new Dictionary<string, object>
            {
               { "name", "parent" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "parentType", new Dictionary<string, object>
            {
               { "name", "parentType" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "parents", new Dictionary<string, object>
            {
               { "name", "parents" },
               { "type", "string" },
               { "multiValued", true },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "description", new Dictionary<string, object>
            {
               { "name", "description" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "path", new Dictionary<string, object>
            {
               { "name", "path" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "fullPath", new Dictionary<string, object>
            {
               { "name", "fullPath" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "flags", new Dictionary<string, object>
            {
               { "name", "flags" },
               { "type", "text_general" },
               { "multiValued", true },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "views", new Dictionary<string, object>
            {
               { "name", "views" },
               { "type", "plong" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "size", new Dictionary<string, object>
            {
               { "name", "size" },
               { "type", "plong" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {
            "checksum", new Dictionary<string, object>
            {
               { "name", "checksum" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "thumbnailsId", new Dictionary<string, object>
            {
               // What the thumbnails of a file are stored by when it isn't its id, see MediaFile.
               { "name", "thumbnailsId" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "dateAdded", new Dictionary<string, object>
            {
               { "name", "dateAdded" },
               { "type", "pdate" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "dateCreated", new Dictionary<string, object>
            {
               { "name", "dateCreated" },
               { "type", "pdate" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "dateModified", new Dictionary<string, object>
            {
               { "name", "dateModified" },
               { "type", "pdate" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "dateTaken", new Dictionary<string, object>
            {
               { "name", "dateTaken" },
               { "type", "pdate" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "dateAccessed", new Dictionary<string, object>
            {
               { "name", "dateAccessed" },
               { "type", "pdate" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {
            "contentType", new Dictionary<string, object>
            {
               { "name", "contentType" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "extension", new Dictionary<string, object>
            {
               { "name", "extension" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "thumbnails", new Dictionary<string, object>
            {
               { "name", "thumbnails" },
               { "type", "plong" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {  "duration", new Dictionary<string, object>
            {
               { "name", "duration" },
               { "type", "pdouble" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {  "width", new Dictionary<string, object>
            {
               { "name", "width" },
               { "type", "plong" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {  "height", new Dictionary<string, object>
            {
               { "name", "height" },
               { "type", "plong" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {  "transcript", new Dictionary<string, object>
            {
               { "name", "transcript" },
               { "type", "text_general" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "transcriptLanguage", new Dictionary<string, object>
            {
               { "name", "transcriptLanguage" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "transcriptSegments", new Dictionary<string, object>
            {
               { "name", "transcriptSegments" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", false },
               { "stored", true },
            }
         },
         {  "subtitles", new Dictionary<string, object>
            {
               // JSON list of the video's embedded subtitle streams (index/language/codec), if any.
               // Not the subtitle text itself - each track is extracted from the source file and
               // served on demand, not stored in Solr.
               { "name", "subtitles" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", false },
               { "stored", true },
            }
         },
         {  "fingerprint", new Dictionary<string, object>
            {
               // What a photo looks like as opposed to the checksum of its bytes, see MediaFingerprint.
               { "name", "fingerprint" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "sharpness", new Dictionary<string, object>
            {
               // How sharp a photo is, which tells the one to keep of those that look alike, see MediaSharpness.
               { "name", "sharpness" },
               { "type", "pdouble" },
               { "multiValued", false },
               { "stored", true },
            }
         },
         {  "url", new Dictionary<string, object>
            {
               // The URL a file was downloaded from when it was uploaded as one.
               { "name", "url" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "location", new Dictionary<string, object>
            {
               // Where a photo or a video was taken, of its latitude and its longitude in degrees
               // with a comma between, by which the files around a point can be asked for.
               { "name", "location" },
               { "type", "location" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "located", new Dictionary<string, object>
            {
               // Whether a file says where it was taken, which it has yet to be read for when
               // there's neither, for the ones that don't not to be read again on every scan.
               { "name", "located" },
               { "type", "boolean" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "city", new Dictionary<string, object>
            {
               // The place the location is named after, see MediaPlaces.
               { "name", "city" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "region", new Dictionary<string, object>
            {
               { "name", "region" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         {  "country", new Dictionary<string, object>
            {
               { "name", "country" },
               { "type", "string" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
         // TODO(embedding): once an embedding model is chosen and Solr is upgraded to 9.x+, add a
         // "knn_vector" field type (class: solr.DenseVectorField, vectorDimension: <N>, similarityFunction:
         // "cosine") and a corresponding "embedding" field here for multimodal similarity search.
      };

      private readonly Dictionary<string, Dictionary<string, object>> DynamicFields = new()
      {
         {
            "*_ngram", new Dictionary<string, object>
            {
               { "name", "*_ngram" },
               { "type", "text_ngram" },
               { "multiValued", false },
               { "indexed", true },
               { "stored", true },
            }
         },
      };

      private readonly Dictionary<string, Dictionary<string, object>> CopyFields = new()
      {
         {
            "name_ngram", new Dictionary<string, object>
            {
               { "source", "name" },
               { "dest", "name_ngram" },
            }
         },
         {
            "description_ngram", new Dictionary<string, object>
            {
               { "source", "description" },
               { "dest", "description_ngram" },
            }
         },
         {
            "path_ngram", new Dictionary<string, object>
            {
               { "source", "path" },
               { "dest", "path_ngram" },
            }
         },
         {
            "url_ngram", new Dictionary<string, object>
            {
               { "source", "url" },
               { "dest", "url_ngram" },
            }
         },
         {
            "city_ngram", new Dictionary<string, object>
            {
               { "source", "city" },
               { "dest", "city_ngram" },
            }
         },
         {
            "region_ngram", new Dictionary<string, object>
            {
               { "source", "region" },
               { "dest", "region_ngram" },
            }
         },
         {
            "country_ngram", new Dictionary<string, object>
            {
               { "source", "country" },
               { "dest", "country_ngram" },
            }
         },
      };


      /// <summary>
      /// Returns the Solr server URL.
      /// </summary>
      public string URL => core.Url;

      /// <summary>The name of the core this is the index of.</summary>
      public string Core => core.Name;

      public SolrQueryResults<T> Get(string field, string value)
      {
         return Solr.Query(new SolrQueryByField(field, value));
      }

      public SolrQueryResults<T> Get(ISolrQuery query)
      {
         return Solr.Query(query);
      }

      public SolrQueryResults<T> Get(ISolrQuery query, ICollection<SortOrder> orders)
      {
         return Solr.Query(query, orders);
      }

      public SolrQueryResults<T> Get(string query)
      {
         return Solr.Query(query);
      }

      public SolrQueryResults<T> Get(string query, ICollection<string> fields)
      {
         return Solr.Query(new SolrQuery(query), new QueryOptions { Fields = fields });
      }

      public long Count(string field, string value)
      {
         return Solr.Query(new SolrQueryByField(field, value), new QueryOptions { Rows = 0 }).NumFound;
      }

      public bool Add(T document)
      {
         return Update(document);
      }

      public bool Update(T document)
      {
         try
         {
            Solr.Add(document);
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Update, Because: {}", e.Message);

            return false;
         }
      }

      public bool Update(IEnumerable<T> documents)
      {
         try
         {
            Solr.AddRange(documents);
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Update, Because: {}", e.Message);

            return false;
         }
      }

      public bool Delete(T document)
      {
         try
         {
            Solr.Delete(document);
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Delete, Because: {}", e.Message);

            return false;
         }
      }

      public bool Delete(string id)
      {
         try
         {
            Solr.Delete(id);
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Delete: {}, Because: {}", id, e.Message);

            return false;
         }
      }

      public bool DeleteUnder(string folder)
      {
         try
         {
            var path = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;

            // The folder itself by its exact path, then all there is in it by the start of its. The
            // prefix match is its own delete: as a whole query the path is the value as it is,
            // whereas embedded in a boolean query it would end at the first space or bracket, so a
            // folder whose path holds one would be only partly cleared, or over-cleared.
            Solr.Delete(new SolrQueryByField("fullPath", path));
            Solr.Delete(new SolrQuery("{!prefix f=fullPath}" + path));
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Delete What's Under: {}, Because: {}", folder, e.Message);

            return false;
         }
      }

      public bool DeleteAt(string path)
      {
         try
         {
            var file = Path.TrimEndingDirectorySeparator(path);
            var folder = file + Path.DirectorySeparatorChar;

            // A file is at its very path, and a folder has a separator at the end of its. The prefix
            // match that clears everything inside the folder is its own delete: as a whole query the
            // path is the value as it is, whereas embedded in a boolean query it would end at the
            // first space or bracket, so such a folder would be only partly cleared, or over-cleared.
            Solr.Delete(new SolrQueryByField("fullPath", file) || new SolrQueryByField("fullPath", folder));
            Solr.Delete(new SolrQuery("{!prefix f=fullPath}" + folder));
            Solr.Commit();

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Delete What's At: {}, Because: {}", path, e.Message);

            return false;
         }
      }

      public bool Clear()
      {
         try
         {
            Solr.Delete(SolrQuery.All);
            Solr.Commit();

            Logger.LogInformation("Solr Core Cleared!");

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Clear, Because: {}", e.Message);

            return false;
         }
      }

      public bool ClearHistory()
      {
         try
         {
            SolrQueryResults<T> documents = Solr.Query(new SolrHasValueQuery("dateAccessed"), new QueryOptions
            {
               Fields = ["id"]
            });

            if (documents.Count == 0)
            {
               return true;
            }

            var updates = documents.Where(document => !string.IsNullOrEmpty(document.Id)).ToList().Select(document => new KeyValuePair<string, IEnumerable<AtomicUpdateSpec>>(
               document.Id!, [new AtomicUpdateSpec("dateAccessed", AtomicUpdateType.Set, null as string)]
            )).ToList();

            foreach (var document in documents)
            {
               var response = Solr.AtomicUpdate(document, new[]
               {
                  new AtomicUpdateSpec("dateAccessed", AtomicUpdateType.Set, null as string),
               });

               Solr.Commit();
            }

            Logger.LogInformation("View History Cleared For {} Document(s)!", documents.Count);

            return true;
         }
         catch (SolrNetException e)
         {
            Logger.LogError("Failed To Clear, Because: {}", e.Message);

            return false;
         }
      }

      public async Task<bool> Ping()
      {
         try
         {
            HttpClient client = Factory.CreateClient();
            HttpResponseMessage response = await client.GetAsync(URL + "/admin/ping");
            return response.IsSuccessStatusCode;
         }
         catch (System.Exception)
         {
            return false;
         }
      }

      public async Task<string?> Version()
      {
         try
         {
            // the server tells of itself beside its cores, a level above the core the URL is of
            var uri = new Uri(new Uri(URL.TrimEnd('/') + "/"), "../admin/info/system?wt=json");

            HttpClient client = Factory.CreateClient();
            using var cancellation = new CancellationTokenSource(VersionTimeoutMilliseconds);
            using HttpResponseMessage response = await client.GetAsync(uri, cancellation.Token);
            if (!response.IsSuccessStatusCode) return null;

            return ParseVersion(await response.Content.ReadAsStringAsync(cancellation.Token));
         }
         catch (System.Exception e)
         {
            Logger.LogDebug("Solr Version Check Failed, Because: {Message}", e.Message);

            return null;
         }
      }

      /// <summary>
      /// Reads the version of the Solr server out of what it tells of its system, as JSON.
      /// </summary>
      public static string? ParseVersion(string json)
      {
         try
         {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.TryGetProperty("lucene", out var lucene)
                && lucene.TryGetProperty("solr-spec-version", out var version)
                && version.ValueKind == JsonValueKind.String ? version.GetString() : null;
         }
         catch (JsonException)
         {
            return null;
         }
      }

      public async Task<bool> AddFieldType(string name, Dictionary<string, object> definition)
      {
         HttpClient client = Factory.CreateClient();
         Dictionary<string, Dictionary<string, object>> data = new Dictionary<string, Dictionary<string, object>>
         {
            { "add-field-type",  definition }
         };
         HttpResponseMessage response = await client.PostAsync(URL + "/schema", new StringContent(JsonSerializer.Serialize(data)));
         return response.IsSuccessStatusCode;
      }

      public async Task<bool> AddField(string name, Dictionary<string, object> definition)
      {
         HttpClient client = Factory.CreateClient();
         Dictionary<string, Dictionary<string, object>> data = new Dictionary<string, Dictionary<string, object>>
         {
            { "add-field",  definition }
         };
         HttpResponseMessage response = await client.PostAsync(URL + "/schema", new StringContent(JsonSerializer.Serialize(data)));
         return response.IsSuccessStatusCode;
      }

      public async Task<bool> AddDynamicField(string name, Dictionary<string, object> definition)
      {
         HttpClient client = Factory.CreateClient();
         Dictionary<string, Dictionary<string, object>> data = new Dictionary<string, Dictionary<string, object>>
         {
            { "add-dynamic-field",  definition }
         };
         HttpResponseMessage response = await client.PostAsync(URL + "/schema", new StringContent(JsonSerializer.Serialize(data)));
         return response.IsSuccessStatusCode;
      }

      public async Task<bool> AddCopyField(string name, Dictionary<string, object> definition)
      {
         HttpClient client = Factory.CreateClient();
         Dictionary<string, Dictionary<string, object>> data = new Dictionary<string, Dictionary<string, object>>
         {
            { "add-copy-field",  definition }
         };
         HttpResponseMessage response = await client.PostAsync(URL + "/schema", new StringContent(JsonSerializer.Serialize(data)));
         return response.IsSuccessStatusCode;
      }

      public async Task<bool> FieldTypeExistsAsync(string name)
      {
         HttpClient client = Factory.CreateClient();
         HttpResponseMessage response = await client.GetAsync(URL + "/schema/fieldtypes/" + name);
         return response.IsSuccessStatusCode;
      }

      public async Task<bool> FieldExistsAsync(string name)
      {
         HttpClient client = Factory.CreateClient();
         HttpResponseMessage response = await client.GetAsync(URL + "/schema/");

         response.EnsureSuccessStatusCode();

         string content = await response.Content.ReadAsStringAsync();
         var json = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, object>>>(content);

         if (json == null || !json.ContainsKey("schema") || !json["schema"].ContainsKey("fields"))
         {
            throw new InvalidOperationException("Invalid schema structure received from the server.");
         }

         var fieldsJson = json["schema"]["fields"].ToString();
         if (string.IsNullOrEmpty(fieldsJson))
         {
            throw new InvalidOperationException("Fields data is null or empty in the schema.");
         }

         var fields = JsonSerializer.Deserialize<IEnumerable<Dictionary<string, object>>>(fieldsJson) ?? throw new InvalidOperationException("Failed to deserialize fields data.");

         foreach (var item in fields)
         {
            if (item.TryGetValue("name", out var fieldName) && fieldName?.ToString() == name)
            {
               return true;
            }
         }

         return false;
      }

      public async Task<bool> DynamicFieldExistsAsync(string name)
      {
         HttpClient client = Factory.CreateClient();
         HttpResponseMessage response = await client.GetAsync(URL + "/schema/");

         response.EnsureSuccessStatusCode();

         string content = await response.Content.ReadAsStringAsync();
         var json = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, object>>>(content);

         if (json == null || !json.ContainsKey("schema") || json["schema"] is not Dictionary<string, object> schemaDict || !schemaDict.ContainsKey("dynamicFields"))
         {
            throw new InvalidOperationException("Invalid schema structure received from the server.");
         }

         var dynamicFieldsJson = schemaDict["dynamicFields"].ToString();
         if (string.IsNullOrEmpty(dynamicFieldsJson))
         {
            throw new InvalidOperationException("Dynamic fields data is null or empty in the schema.");
         }

         var dynamicFields = JsonSerializer.Deserialize<IEnumerable<Dictionary<string, object>>>(dynamicFieldsJson) ?? throw new InvalidOperationException("Failed to deserialize dynamic fields data.");

         foreach (var item in dynamicFields)
         {
            if (item.TryGetValue("name", out var fieldName) && fieldName?.ToString() == name)
            {
               return true;
            }
         }

         return false;
      }

      public async Task<bool> CopyFieldExistsAsync(string name)
      {
         HttpClient client = Factory.CreateClient();
         HttpResponseMessage response = await client.GetAsync(URL + "/schema/");

         response.EnsureSuccessStatusCode();

         string content = await response.Content.ReadAsStringAsync();
         var json = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, object>>>(content);

         if (json == null || !json.ContainsKey("schema") || json["schema"] is not Dictionary<string, object> schemaDict || !schemaDict.ContainsKey("copyFields"))
         {
            throw new InvalidOperationException("Invalid schema structure received from the server.");
         }

         var copyFieldsJson = schemaDict["copyFields"].ToString();
         if (string.IsNullOrEmpty(copyFieldsJson))
         {
            throw new InvalidOperationException("Copy fields data is null or empty in the schema.");
         }

         var copyFields = JsonSerializer.Deserialize<IEnumerable<Dictionary<string, object>>>(copyFieldsJson) ?? throw new InvalidOperationException("Failed to deserialize copy fields data.");
         foreach (var item in copyFields)
         {
            if (item.TryGetValue("dest", out var fieldName) && fieldName?.ToString() == name)
            {
               return true;
            }
         }

         return false;
      }

      public void Initialize()
      {
         uint retries = 30;

         Logger.LogInformation("Waiting For Solr Server...");

         while (true)
         {
            if (Ping().Result)
            {
               break;
            }

            if (--retries == 0)
            {
               Logger.LogError("Timeout While Waiting For Solr Server!");

               break;
            }

            Thread.Sleep(6000);
         }

         try
         {
            // Ensure the required field types are defined and define them otherwise.
            foreach (var key in Types.Keys)
            {
               if (!FieldTypeExistsAsync(key).Result)
               {
                  Logger.LogInformation("Schema Field Type Not Found: {}", key);

                  if (AddFieldType(key, Types[key]).Result)
                  {
                     Logger.LogInformation("Schema Field Type Added: {}", key);
                  }
                  else
                  {
                     Logger.LogError("Failed To Add Schema Field Type: {}", key);
                  }
               }
            }

            // Ensure the required fields are defined and define them otherwise.
            foreach (var key in Fields.Keys)
            {
               if (!FieldExistsAsync(key).Result)
               {
                  Logger.LogInformation("Schema Field Not Found: {}", key);

                  if (AddField(key, Fields[key]).Result)
                  {
                     Logger.LogInformation("Schema Field Added: {}", key);
                  }
                  else
                  {
                     Logger.LogError("Failed To Add Schema Field: {}", key);
                  }
               }
            }

            // Ensure the required dynamic fields are defined and define them otherwise.
            foreach (var key in DynamicFields.Keys)
            {
               if (!DynamicFieldExistsAsync(key).Result)
               {
                  Logger.LogInformation("Dynamic Schema Field Not Found: {}", key);

                  if (AddDynamicField(key, DynamicFields[key]).Result)
                  {
                     Logger.LogInformation("Dynamic Schema Field Added: {}", key);
                  }
                  else
                  {
                     Logger.LogError("Failed To Add Dynamic Schema Field: {}", key);
                  }
               }
            }

            // Ensure the required copy fields are defined and define them otherwise.
            foreach (var key in CopyFields.Keys)
            {
               if (!CopyFieldExistsAsync(key).Result)
               {
                  Logger.LogInformation("Copy Schema Field Not Found: {}", key);

                  if (AddCopyField(key, CopyFields[key]).Result)
                  {
                     Logger.LogInformation("Copy Schema Field Added: {}", key);
                  }
                  else
                  {
                     Logger.LogError("Failed To Add Copy Schema Field: {}", key);
                  }
               }
            }

            Logger.LogInformation("Solr Index Service Initialized.");
         }
         catch (System.Exception e)
         {
            Logger.LogError("Solr Connection Error: {}", e.Message);

            throw;
         }
      }
   }
}
