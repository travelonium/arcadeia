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
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Arcadeia.Users
{
   /// <summary>
   /// The users, kept in a SQLite database next to the thumbnails one. There are few of them and
   /// they're read on every request, so they're all held in memory and written through.
   /// </summary>
   public class UserStore : IUserStore
   {
      private readonly object _lock = new();
      private readonly string _connectionString;
      private readonly ILogger<UserStore> _logger;
      private readonly PasswordHasher<User> _hasher = new();
      private Dictionary<string, User> _users = [];

      public UserStore(IOptions<Settings> settings, ILogger<UserStore> logger)
         : this(System.IO.Path.Combine(settings.Value.Thumbnails.Database.Path, "Users.sqlite"), logger)
      {
      }

      public UserStore(string path, ILogger<UserStore> logger)
      {
         _logger = logger;

         var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
         if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

         _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();

         using var connection = Open();
         using var command = connection.CreateCommand();
         command.CommandText = """
            CREATE TABLE IF NOT EXISTS Users (
               Id TEXT PRIMARY KEY NOT NULL,
               Username TEXT NOT NULL UNIQUE,
               PasswordHash TEXT NOT NULL,
               Role TEXT NOT NULL,
               Core TEXT NULL,
               Folders TEXT NOT NULL DEFAULT '[]',
               Disabled INTEGER NOT NULL DEFAULT 0,
               Stamp TEXT NOT NULL,
               Created TEXT NOT NULL
            )
            """;
         command.ExecuteNonQuery();

         // Added after the first of the databases were created
         command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Users') WHERE name = 'Nickname'";

         if (Convert.ToInt64(command.ExecuteScalar()) == 0)
         {
            command.CommandText = "ALTER TABLE Users ADD COLUMN Nickname TEXT NULL";
            command.ExecuteNonQuery();
         }

         // The pictures of the users are kept apart from them, as they're read only when asked for
         command.CommandText = """
            CREATE TABLE IF NOT EXISTS Pictures (
               Id TEXT PRIMARY KEY NOT NULL,
               Data BLOB NOT NULL,
               Version TEXT NOT NULL
            )
            """;
         command.ExecuteNonQuery();

         Load(connection);
      }

      private SqliteConnection Open()
      {
         var connection = new SqliteConnection(_connectionString);
         connection.Open();

         return connection;
      }

      private void Load(SqliteConnection connection)
      {
         var users = new Dictionary<string, User>();

         using var command = connection.CreateCommand();
         command.CommandText = "SELECT Id, Username, PasswordHash, Role, Core, Folders, Disabled, Stamp, Created, Nickname FROM Users";

         using var reader = command.ExecuteReader();
         while (reader.Read())
         {
            var user = new User
            {
               Id = reader.GetString(0),
               Username = reader.GetString(1),
               PasswordHash = reader.GetString(2),
               Role = reader.GetString(3),
               Core = reader.IsDBNull(4) ? null : reader.GetString(4),
               Folders = JsonSerializer.Deserialize<List<string>>(reader.GetString(5)) ?? [],
               Disabled = reader.GetInt64(6) != 0,
               Stamp = reader.GetString(7),
               Created = DateTime.Parse(reader.GetString(8), null, System.Globalization.DateTimeStyles.RoundtripKind),
               Nickname = reader.IsDBNull(9) ? null : reader.GetString(9),
            };

            users[user.Id] = user;
         }

         reader.Close();

         command.CommandText = "SELECT Id, Version FROM Pictures";

         using var pictures = command.ExecuteReader();
         while (pictures.Read())
         {
            if (users.TryGetValue(pictures.GetString(0), out var user)) user.Picture = pictures.GetString(1);
         }

         _users = users;
      }

      private static void Bind(SqliteCommand command, User user)
      {
         command.Parameters.AddWithValue("@id", user.Id);
         command.Parameters.AddWithValue("@username", user.Username);
         command.Parameters.AddWithValue("@hash", user.PasswordHash);
         command.Parameters.AddWithValue("@role", user.Role);
         command.Parameters.AddWithValue("@core", (object?)user.Core ?? DBNull.Value);
         command.Parameters.AddWithValue("@folders", JsonSerializer.Serialize(user.Folders));
         command.Parameters.AddWithValue("@disabled", user.Disabled ? 1 : 0);
         command.Parameters.AddWithValue("@stamp", user.Stamp);
         command.Parameters.AddWithValue("@created", user.Created.ToString("O"));
         command.Parameters.AddWithValue("@nickname", (object?)user.Nickname ?? DBNull.Value);
      }

      private static string NewStamp() => Guid.NewGuid().ToString("N");

      public bool Any { get { lock (_lock) return _users.Count > 0; } }

      public IReadOnlyList<User> All { get { lock (_lock) return [.. _users.Values.OrderBy(x => x.Created).Select(x => x.Clone())]; } }

      public int Admins { get { lock (_lock) return _users.Values.Count(x => x.IsAdmin && !x.Disabled); } }

      public User? Get(string id)
      {
         lock (_lock) return _users.TryGetValue(id, out var user) ? user.Clone() : null;
      }

      public User? Find(string username)
      {
         username = Usernames.Normalize(username);

         lock (_lock) return _users.Values.FirstOrDefault(x => x.Username == username)?.Clone();
      }

      public User? Create(string username, string password, string role, string? core = null, bool first = false)
      {
         username = Usernames.Normalize(username);

         if (!Usernames.IsValid(username)) throw new ArgumentException(Usernames.Rule);
         if (!Passwords.IsValid(password)) throw new ArgumentException(Passwords.Rule);
         if (!UserRoles.IsValid(role)) throw new ArgumentException("There's no such role.");

         var user = new User
         {
            Id = Guid.NewGuid().ToString("N"),
            Username = username,
            PasswordHash = "",
            Role = role,
            Core = core,
            Stamp = NewStamp(),
         };

         user.PasswordHash = _hasher.HashPassword(user, password);

         lock (_lock)
         {
            using var connection = Open();
            using var command = connection.CreateCommand();

            // The first user is inserted only into an empty table, in the one statement, so that
            // two setups at once can't both succeed.
            command.CommandText = """
               INSERT INTO Users (Id, Username, PasswordHash, Role, Core, Folders, Disabled, Stamp, Created, Nickname)
               SELECT @id, @username, @hash, @role, @core, @folders, @disabled, @stamp, @created, @nickname
               WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Username = @username)
               """ + (first ? " AND NOT EXISTS (SELECT 1 FROM Users)" : "");

            Bind(command, user);

            if (command.ExecuteNonQuery() != 1) return null;

            _users[user.Id] = user;

            _logger.LogInformation("User Created: {} ({})", user.Username, user.Role);

            return user.Clone();
         }
      }

      public bool Update(User user)
      {
         if (!UserRoles.IsValid(user.Role)) throw new ArgumentException("There's no such role.");

         var nickname = Nicknames.Normalize(user.Nickname);

         if (!Nicknames.IsValid(nickname)) throw new ArgumentException(Nicknames.Rule);

         lock (_lock)
         {
            if (!_users.TryGetValue(user.Id, out var existing)) return false;

            var updated = user.Clone();

            updated.Nickname = nickname;

            // The name of a user never changes, as their home folder is named after it
            updated.Username = existing.Username;

            // Nor does their picture here, which is set on its own
            updated.Picture = existing.Picture;

            // Sessions end when what they were granted on no longer holds
            if (updated.Role != existing.Role || (updated.Disabled && !existing.Disabled) || updated.PasswordHash != existing.PasswordHash)
            {
               updated.Stamp = NewStamp();
            }

            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
               UPDATE Users SET PasswordHash = @hash, Role = @role, Core = @core, Folders = @folders, Disabled = @disabled, Stamp = @stamp, Nickname = @nickname
               WHERE Id = @id
               """;

            Bind(command, updated);

            if (command.ExecuteNonQuery() != 1) return false;

            _users[updated.Id] = updated;

            return true;
         }
      }

      public bool Delete(string id)
      {
         lock (_lock)
         {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Users WHERE Id = @id";
            command.Parameters.AddWithValue("@id", id);

            if (command.ExecuteNonQuery() != 1) return false;

            command.CommandText = "DELETE FROM Pictures WHERE Id = @id";
            command.ExecuteNonQuery();

            if (_users.Remove(id, out var user)) _logger.LogInformation("User Deleted: {}", user.Username);

            return true;
         }
      }

      public bool VerifyPassword(User user, string password)
      {
         if (string.IsNullOrEmpty(password)) return false;

         return _hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
      }

      public User? SetPicture(string id, byte[]? picture)
      {
         lock (_lock)
         {
            if (!_users.TryGetValue(id, out var user)) return null;

            using var connection = Open();
            using var command = connection.CreateCommand();
            command.Parameters.AddWithValue("@id", id);

            string? version = null;

            if (picture is null || picture.Length == 0)
            {
               command.CommandText = "DELETE FROM Pictures WHERE Id = @id";
            }
            else
            {
               version = NewStamp();

               command.CommandText = """
                  INSERT INTO Pictures (Id, Data, Version) VALUES (@id, @data, @version)
                  ON CONFLICT(Id) DO UPDATE SET Data = excluded.Data, Version = excluded.Version
                  """;
               command.Parameters.Add("@data", SqliteType.Blob).Value = picture;
               command.Parameters.AddWithValue("@version", version);
            }

            command.ExecuteNonQuery();

            user.Picture = version;

            return user.Clone();
         }
      }

      public byte[]? GetPicture(string id)
      {
         using var connection = Open();
         using var command = connection.CreateCommand();
         command.CommandText = "SELECT Data FROM Pictures WHERE Id = @id";
         command.Parameters.AddWithValue("@id", id);

         return command.ExecuteScalar() as byte[];
      }

      public User? SetPassword(string id, string password)
      {
         if (!Passwords.IsValid(password)) throw new ArgumentException(Passwords.Rule);

         lock (_lock)
         {
            if (!_users.TryGetValue(id, out var existing)) return null;

            var user = existing.Clone();
            user.PasswordHash = _hasher.HashPassword(user, password);

            return Update(user) ? _users[id].Clone() : null;
         }
      }

      public User? SetNickname(string id, string? nickname)
      {
         nickname = Nicknames.Normalize(nickname);

         if (!Nicknames.IsValid(nickname)) throw new ArgumentException(Nicknames.Rule);

         lock (_lock)
         {
            // Re-read the stored record under the lock and change only the nickname, so whatever an
            // admin changed on this account since the caller read their copy (role, disabled, folders,
            // password) is carried forward rather than reverted by a whole-record write.
            if (!_users.TryGetValue(id, out var existing)) return null;

            var user = existing.Clone();
            user.Nickname = nickname;

            return Update(user) ? _users[id].Clone() : null;
         }
      }

      public User? AddFolders(string id, IEnumerable<string> folders)
      {
         lock (_lock)
         {
            // Re-read under the lock, like SetNickname, so only the folders change
            if (!_users.TryGetValue(id, out var existing)) return null;

            var user = existing.Clone();
            user.Folders = user.Folders.Concat(folders).Distinct().ToList();

            return Update(user) ? _users[id].Clone() : null;
         }
      }
   }
}
