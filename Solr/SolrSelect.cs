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

      /// <summary>Why a value isn't passed on, or null when it is.</summary>
      private static string? Refusal(string name, string value)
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

         if ((name == "defType" || name.EndsWith(".defType")) && !QueryParsers.Contains(value)) return $"The query parser {value} isn't allowed.";

         return null;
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
