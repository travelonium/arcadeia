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
   public static class UserRoles
   {
      public const string Admin = "Admin";
      public const string User = "User";

      public static bool IsValid(string? role) => role is Admin or User;
   }

   public class User
   {
      public required string Id { get; init; }

      public required string Username { get; set; }

      public required string PasswordHash { get; set; }

      public required string Role { get; set; }

      /// <summary>The Solr core of the user, or null for the default one of the Solr.URL setting.</summary>
      public string? Core { get; set; }

      /// <summary>The folders an admin has assigned to the user besides their home.</summary>
      public List<string> Folders { get; set; } = [];

      public bool Disabled { get; set; }

      /// <summary>
      /// Changes whenever the sessions of the user are to end: on a change of password or role
      /// and on disabling. A cookie carrying an older stamp is refused.
      /// </summary>
      public required string Stamp { get; set; }

      public DateTime Created { get; init; } = DateTime.UtcNow;

      /// <summary>
      /// What the user is called where they're shown, when it isn't by their username, which
      /// they still sign in with. Null when they have none.
      /// </summary>
      public string? Nickname { get; set; }

      /// <summary>
      /// What tells the picture of the user from the one they had before, or null when they
      /// have none. The picture itself is kept in the store and read from it when it's asked for.
      /// </summary>
      public string? Picture { get; set; }

      public bool IsAdmin => Role == UserRoles.Admin;

      public User Clone() => (User)MemberwiseClone();
   }
}
