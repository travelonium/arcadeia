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

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Arcadeia.Configuration;

namespace Arcadeia.Users
{
   /// <summary>
   /// What's hidden from whom: a file or a folder, and those who aren't to have it in their library.
   /// </summary>
   /// <param name="Path">The full path, without a separator at its end.</param>
   /// <param name="Users">The ids of the users it's hidden from.</param>
   /// <param name="Roles">The roles it's hidden from, which is that of the users alone.</param>
   public record Restriction(string Path, IReadOnlyList<string> Users, IReadOnlyList<string> Roles);

   public interface IRestrictionStore
   {
      IReadOnlyList<Restriction> All { get; }

      /// <summary>A number that's another one after every change, for what's kept of the rules elsewhere.</summary>
      long Version { get; }

      /// <summary>What's set on a path itself, or null when there's nothing set on it.</summary>
      Restriction? Of(string path);

      /// <summary>What's set on the folders a path is in, the nearest last.</summary>
      IReadOnlyList<Restriction> Above(string path);

      /// <summary>Sets whom a path is hidden from in place of whom it was, which removes it when that's nobody.</summary>
      void Set(string path, IEnumerable<string> users, IEnumerable<string> roles);

      bool Remove(string path);

      /// <summary>Carries what's set on a path and on all there is in it to where it has been moved.</summary>
      void Move(string from, string to);

      /// <summary>Removes what's set on a path and on all there is in it.</summary>
      void RemoveUnder(string path);

      /// <summary>Removes a user from all they were named in.</summary>
      void RemoveUser(string id);

      /// <summary>The paths that are hidden from a user. None is from an admin.</summary>
      IReadOnlyList<string> HiddenFrom(User user);
   }

   /// <summary>
   /// The restrictions, kept in the database of the users. They're asked of every file a scan
   /// comes by, so they're all held in memory and written through.
   /// </summary>
   public class RestrictionStore : IRestrictionStore
   {
      private const string RolePrefix = "role:";

      private readonly object _lock = new();
      private readonly string _connectionString;
      private long _version;

      public long Version => Interlocked.Read(ref _version);

      // The subjects of each path: the ids of the users, and the roles behind their prefix
      private Dictionary<string, HashSet<string>> _rules = new(StringComparer.Ordinal);

      public RestrictionStore(IOptions<Settings> settings)
         : this(System.IO.Path.Combine(settings.Value.Thumbnails.Database.Path, "Users.sqlite"))
      {
      }

      public RestrictionStore(string path)
      {
         var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
         if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

         _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();

         using var connection = Open();
         using var command = connection.CreateCommand();
         command.CommandText = """
            CREATE TABLE IF NOT EXISTS Restrictions (
               Path TEXT NOT NULL,
               Subject TEXT NOT NULL,
               PRIMARY KEY (Path, Subject)
            )
            """;
         command.ExecuteNonQuery();

         command.CommandText = "SELECT Path, Subject FROM Restrictions";

         using var reader = command.ExecuteReader();
         while (reader.Read())
         {
            var key = reader.GetString(0);

            if (!_rules.TryGetValue(key, out var subjects)) _rules[key] = subjects = new(StringComparer.Ordinal);

            subjects.Add(reader.GetString(1));
         }
      }

      private SqliteConnection Open()
      {
         var connection = new SqliteConnection(_connectionString);
         connection.Open();

         return connection;
      }

      private static Restriction Describe(string path, HashSet<string> subjects)
      {
         return new Restriction(path,
                                [.. subjects.Where(subject => !subject.StartsWith(RolePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)],
                                [.. subjects.Where(subject => subject.StartsWith(RolePrefix, StringComparison.Ordinal)).Select(subject => subject[RolePrefix.Length..]).Order(StringComparer.Ordinal)]);
      }

      /// <summary>Writes the rules that are to replace the ones there are, and takes them up once they're written.</summary>
      private void Replace(Dictionary<string, HashSet<string>> rules)
      {
         using var connection = Open();
         using var transaction = connection.BeginTransaction();

         using (var clear = connection.CreateCommand())
         {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM Restrictions";
            clear.ExecuteNonQuery();
         }

         using (var insert = connection.CreateCommand())
         {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO Restrictions (Path, Subject) VALUES ($path, $subject)";

            var path = insert.Parameters.Add("$path", SqliteType.Text);
            var subject = insert.Parameters.Add("$subject", SqliteType.Text);

            foreach (var rule in rules)
            {
               foreach (var one in rule.Value)
               {
                  path.Value = rule.Key;
                  subject.Value = one;
                  insert.ExecuteNonQuery();
               }
            }
         }

         transaction.Commit();

         _rules = rules;

         Interlocked.Increment(ref _version);
      }

      private Dictionary<string, HashSet<string>> Copy()
      {
         return _rules.ToDictionary(rule => rule.Key, rule => new HashSet<string>(rule.Value, StringComparer.Ordinal), StringComparer.Ordinal);
      }

      public IReadOnlyList<Restriction> All
      {
         get
         {
            lock (_lock)
            {
               return [.. _rules.OrderBy(rule => rule.Key, StringComparer.Ordinal).Select(rule => Describe(rule.Key, rule.Value))];
            }
         }
      }

      public Restriction? Of(string path)
      {
         var key = LibraryPaths.Normalize(path);

         if (key is null) return null;

         lock (_lock)
         {
            return _rules.TryGetValue(key, out var subjects) ? Describe(key, subjects) : null;
         }
      }

      public IReadOnlyList<Restriction> Above(string path)
      {
         var key = LibraryPaths.Normalize(path);

         if (key is null) return [];

         lock (_lock)
         {
            return [.. _rules.Where(rule => rule.Key != key && LibraryPaths.IsWithin(key, rule.Key))
                             .OrderBy(rule => rule.Key.Length)
                             .Select(rule => Describe(rule.Key, rule.Value))];
         }
      }

      public void Set(string path, IEnumerable<string> users, IEnumerable<string> roles)
      {
         var key = LibraryPaths.Normalize(path) ?? throw new ArgumentException("It isn't a path.", nameof(path));

         HashSet<string> subjects = new(users.Concat(roles.Select(role => RolePrefix + role)), StringComparer.Ordinal);

         lock (_lock)
         {
            var rules = Copy();

            if (subjects.Count == 0) rules.Remove(key); else rules[key] = subjects;

            Replace(rules);
         }
      }

      public bool Remove(string path)
      {
         var key = LibraryPaths.Normalize(path);

         lock (_lock)
         {
            if (key is null || !_rules.ContainsKey(key)) return false;

            var rules = Copy();

            rules.Remove(key);

            Replace(rules);

            return true;
         }
      }

      public void Move(string from, string to)
      {
         var source = LibraryPaths.Normalize(from);
         var destination = LibraryPaths.Normalize(to);

         if (source is null || destination is null || source == destination) return;

         lock (_lock)
         {
            if (!_rules.Keys.Any(key => LibraryPaths.IsWithin(key, source))) return;

            var rules = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach (var rule in Copy())
            {
               var key = LibraryPaths.IsWithin(rule.Key, source) ? destination + rule.Key[source.Length..] : rule.Key;

               // What was set where it's moved to is hidden from those of both
               if (rules.TryGetValue(key, out var subjects)) subjects.UnionWith(rule.Value); else rules[key] = rule.Value;
            }

            Replace(rules);
         }
      }

      public void RemoveUnder(string path)
      {
         var key = LibraryPaths.Normalize(path);

         if (key is null) return;

         lock (_lock)
         {
            if (!_rules.Keys.Any(rule => LibraryPaths.IsWithin(rule, key))) return;

            Replace(Copy().Where(rule => !LibraryPaths.IsWithin(rule.Key, key)).ToDictionary(rule => rule.Key, rule => rule.Value, StringComparer.Ordinal));
         }
      }

      public void RemoveUser(string id)
      {
         lock (_lock)
         {
            if (!_rules.Values.Any(subjects => subjects.Contains(id))) return;

            var rules = Copy();

            foreach (var key in rules.Keys.ToList())
            {
               rules[key].Remove(id);

               if (rules[key].Count == 0) rules.Remove(key);
            }

            Replace(rules);
         }
      }

      public IReadOnlyList<string> HiddenFrom(User user)
      {
         if (user.IsAdmin) return [];

         var role = RolePrefix + user.Role;

         lock (_lock)
         {
            if (_rules.Count == 0) return [];

            return [.. _rules.Where(rule => rule.Value.Contains(user.Id) || rule.Value.Contains(role)).Select(rule => rule.Key)];
         }
      }
   }
}
