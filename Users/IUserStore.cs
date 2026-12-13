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

namespace Arcadeia.Users
{
   public interface IUserStore
   {
      /// <summary>Whether there's any user at all. The setup is offered while there's none.</summary>
      bool Any { get; }

      IReadOnlyList<User> All { get; }

      User? Get(string id);

      User? Find(string username);

      /// <summary>
      /// Creates a user. With <paramref name="first"/> set, it's created only when there's no
      /// user yet, which is checked and done at once.
      /// </summary>
      /// <returns>The user, or null when the name is taken or it wasn't to be the first.</returns>
      User? Create(string username, string password, string role, string? core = null, bool first = false);

      /// <summary>Stores the changes made to a user read from the store.</summary>
      bool Update(User user);

      bool Delete(string id);

      bool VerifyPassword(User user, string password);

      /// <summary>Sets the password of a user, which ends their sessions.</summary>
      User? SetPassword(string id, string password);

      /// <summary>
      /// Sets the nickname of a user and nothing else, re-reading the stored record under the lock
      /// so a self-service profile change can't revert a role, disable, password or folder change an
      /// admin made in between.
      /// </summary>
      /// <returns>The user as they are now, or null when there's no such user.</returns>
      User? SetNickname(string id, string? nickname);

      /// <summary>
      /// Adds folders to those of a user and changes nothing else, re-reading the stored record under
      /// the lock so a password, role, disable or nickname change made in between isn't reverted.
      /// </summary>
      /// <returns>The user as they are now, or null when there's no such user.</returns>
      User? AddFolders(string id, IEnumerable<string> folders);

      /// <summary>
      /// Sets the picture of a user, or removes it when given nothing.
      /// </summary>
      /// <returns>The user as they are now, or null when there's no such user.</returns>
      User? SetPicture(string id, byte[]? picture);

      /// <summary>The picture of a user, or null when they have none.</summary>
      byte[]? GetPicture(string id);

      /// <summary>How many admins that aren't disabled there are.</summary>
      int Admins { get; }
   }

   public static partial class Usernames
   {
      [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{0,31}$")]
      private static partial System.Text.RegularExpressions.Regex Pattern();

      public const string Rule = "A username is 1 to 32 lowercase letters, digits, dots, dashes or underscores, starting with a letter or a digit.";

      /// <summary>A username names the home folder of its user, so it's kept to what's safe in a path.</summary>
      public static bool IsValid(string? username)
      {
         return !string.IsNullOrEmpty(username) && Pattern().IsMatch(username) && !username.EndsWith('.') && !username.Contains("..");
      }

      public static string Normalize(string? username) => (username ?? "").Trim().ToLowerInvariant();
   }

   public static class Nicknames
   {
      public const int MaximumLength = 64;

      public const string Rule = "A nickname is up to 64 characters on one line.";

      /// <summary>A nickname as it's kept: without the space around it, and nothing when there's nothing in it.</summary>
      public static string? Normalize(string? nickname)
      {
         nickname = nickname?.Trim();

         return string.IsNullOrEmpty(nickname) ? null : nickname;
      }

      /// <summary>Whether a nickname that has been normalized is one that's taken. None at all is.</summary>
      public static bool IsValid(string? nickname)
      {
         return nickname is null || (nickname.Length <= MaximumLength && !nickname.Any(char.IsControl));
      }
   }

   public static class Passwords
   {
      public const int MinimumLength = 8;

      public const string Rule = "A password is at least 8 characters.";

      public static bool IsValid(string? password) => !string.IsNullOrEmpty(password) && password.Length >= MinimumLength && password.Length <= 1024;
   }
}
