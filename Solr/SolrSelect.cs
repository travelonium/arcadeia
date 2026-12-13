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

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Arcadeia.Solr
{
   /// <summary>
   /// Decides what of a search of a client is passed on to Solr. A request is rebuilt out of the
   /// parameters that are known and nothing else, so that it can't be made to read another core
   /// or to do anything but a search of the core of the caller.
   /// </summary>
   public static partial class SolrSelect
   {
      /// <summary>The parameters of a search itself.</summary>
      private static readonly HashSet<string> Parameters = new(StringComparer.Ordinal)
      {
         "q", "fq", "fl", "sort", "rows", "start", "q.op", "defType", "qf", "json.facet",
      };

      /// <summary>The parameters of a subquery, which follow its name and a dot.</summary>
      private static readonly HashSet<string> SubqueryParameters = new(StringComparer.Ordinal)
      {
         "q", "fq", "fl", "sort", "rows", "start",
      };

      /// <summary>The subqueries the fields of a search may name.</summary>
      private static readonly HashSet<string> Subqueries = new(StringComparer.Ordinal)
      {
         "children", "duplicates",
      };

      private static readonly HashSet<string> QueryParsers = new(StringComparer.OrdinalIgnoreCase)
      {
         "edismax", "dismax", "lucene",
      };

      /// <summary>The query parsers the local parameters of a value may ask for.</summary>
      private static readonly HashSet<string> LocalParsers = new(StringComparer.OrdinalIgnoreCase)
      {
         "field", "term", "terms", "frange", "prefix",
      };

      [GeneratedRegex(@"\{!\s*([^\s}=]*)([\s}=]?)")]
      private static partial Regex LocalParameters();

      private static bool IsAllowed(string name)
      {
         if (Parameters.Contains(name)) return true;

         var dot = name.IndexOf('.');

         return dot > 0 && Subqueries.Contains(name[..dot]) && SubqueryParameters.Contains(name[(dot + 1)..]);
      }

      /// <summary>What a facet may be told besides its type and its field, which are all numbers.</summary>
      private static readonly HashSet<string> FacetNumbers = new(StringComparer.Ordinal)
      {
         "limit", "mincount", "offset",
      };

      private static readonly HashSet<string> FacetSorts = new(StringComparer.Ordinal)
      {
         "count desc", "count asc", "index asc", "index desc",
      };

      [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
      private static partial Regex PlainName();

      /// <summary>
      /// A value with what its backslashes stand for in place of them, as a query parser or a
      /// reader of JSON would have it: ! and \! are both an exclamation mark to them.
      /// </summary>
      private static string Unescaped(string value)
      {
         if (!value.Contains('\\')) return value;

         var result = new StringBuilder(value.Length);

         for (int i = 0; i < value.Length; i++)
         {
            if (value[i] != '\\' || i + 1 >= value.Length)
            {
               result.Append(value[i]);
            }
            else if ((value[i + 1] == 'u' || value[i + 1] == 'U') && i + 5 < value.Length &&
                     ushort.TryParse(value.AsSpan(i + 2, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code))
            {
               result.Append((char)code);
               i += 5;
            }
            else
            {
               result.Append(value[++i]);
            }
         }

         return result.ToString();
      }

      /// <summary>Why a value isn't passed on, or null when it is.</summary>
      private static string? Refusal(string name, string value)
      {
         // What's refused is refused however it's spelled, so the value is looked at as it is
         // and as it's left once its backslashes are read, and read again, until none is left.
         for (int i = 0; i < 8; i++)
         {
            var error = RefusalOfText(value);

            if (error is not null) return error;

            var unescaped = Unescaped(value);

            if (unescaped == value) break;

            if (i == 7) return "The value is escaped too many times over.";

            value = unescaped;
         }

         if ((name == "defType" || name.EndsWith(".defType")) && !QueryParsers.Contains(value)) return $"The query parser {value} isn't allowed.";

         return null;
      }

      private static string? RefusalOfText(string value)
      {
         // A macro is expanded before anything else is read, so it could spell out what's refused
         if (value.Contains("${")) return "Macros aren't allowed.";

         // The one way into another core through a search: a join or a subquery from its index
         if (value.Contains("fromIndex", StringComparison.OrdinalIgnoreCase)) return "Other indexes aren't allowed.";

         foreach (Match match in LocalParameters().Matches(value))
         {
            // The parser is to be named first and plainly, as in {!terms f=checksum}
            if (match.Groups[2].Value == "=" || !LocalParsers.Contains(match.Groups[1].Value))
            {
               return $"The query parser {match.Groups[1].Value} isn't allowed.";
            }
         }

         // The parser is the one named first, which a type named after it isn't to change
         if (LocalType().IsMatch(value)) return "The type of a query parser isn't allowed.";

         return null;
      }

      [GeneratedRegex(@"\{![^}]*[\s]type\s*=", RegexOptions.IgnoreCase)]
      private static partial Regex LocalType();

      /// <summary>
      /// The facets to send to Solr for those of a client: they're read as the JSON they are and
      /// written anew out of what's known of them, so that nothing is passed on as it was sent.
      /// A facet counts the values of a field and nothing else, as a query in one would be read
      /// by Solr after the JSON, where no text of it can be told from here.
      /// </summary>
      /// <returns>The facets, or null with why they're refused.</returns>
      private static string? Facets(string value, out string? error)
      {
         try
         {
            return FacetsOf(JsonNode.Parse(value), out error);
         }
         catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
         {
            // Not JSON, or a name given twice
            error = "The facets aren't valid JSON.";

            return null;
         }
      }

      private static string? FacetsOf(JsonNode? root, out string? error)
      {

         if (root is not JsonObject facets)
         {
            error = "The facets aren't valid.";

            return null;
         }

         var output = new JsonObject();

         foreach (var (name, node) in facets)
         {
            if (!PlainName().IsMatch(name) || node is not JsonObject facet || output.ContainsKey(name))
            {
               error = $"The facet {name} isn't allowed.";

               return null;
            }

            var rebuilt = new JsonObject();

            foreach (var (key, item) in facet)
            {
               if (item is not JsonValue || rebuilt.ContainsKey(key))
               {
                  error = $"The {key} of the facet {name} isn't allowed.";

                  return null;
               }

               var kind = item.GetValueKind();

               if (key == "type" && kind == JsonValueKind.String && item.GetValue<string>() == "terms")
               {
                  rebuilt[key] = "terms";
               }
               else if (key == "field" && kind == JsonValueKind.String && PlainName().IsMatch(item.GetValue<string>()))
               {
                  rebuilt[key] = item.GetValue<string>();
               }
               else if (key == "sort" && kind == JsonValueKind.String && FacetSorts.Contains(item.GetValue<string>()))
               {
                  rebuilt[key] = item.GetValue<string>();
               }
               else if (FacetNumbers.Contains(key) && kind == JsonValueKind.Number && item.AsValue().TryGetValue<int>(out var number))
               {
                  rebuilt[key] = number;
               }
               else
               {
                  error = $"The {key} of the facet {name} isn't allowed.";

                  return null;
               }
            }

            if (!rebuilt.ContainsKey("type") || !rebuilt.ContainsKey("field"))
            {
               error = $"The facet {name} is to be of the terms of a field.";

               return null;
            }

            output[name] = rebuilt;
         }

         error = null;

         return output.ToJsonString();
      }

      /// <summary>
      /// The parameters to send to Solr for those of a client. The ones that aren't known are
      /// dropped, and the search is refused altogether for a value that isn't allowed.
      /// </summary>
      /// <param name="error">Why the search is refused.</param>
      /// <returns>The parameters, or null when the search is refused.</returns>
      public static List<KeyValuePair<string, string>>? Build(IEnumerable<KeyValuePair<string, string>> input, out string? error)
      {
         var output = new List<KeyValuePair<string, string>>();

         foreach (var (name, value) in input)
         {
            if (!IsAllowed(name)) continue;

            if (name == "json.facet")
            {
               var facets = Facets(value ?? "", out error);

               if (facets is null) return null;

               output.Add(new(name, facets));

               continue;
            }

            error = Refusal(name, value ?? "");

            if (error is not null) return null;

            output.Add(new(name, value ?? ""));
         }

         // Forced, whatever was asked for
         output.Add(new("wt", "json"));
         output.Add(new("expandMacros", "false"));
         output.Add(new("distrib", "false"));

         error = null;

         return output;
      }
   }
}
