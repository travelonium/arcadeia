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

namespace Arcadeia.Security
{
   /// <summary>
   /// The passwords in the options of the mounts never leave the server: they're masked when the
   /// settings are read, and a mask sent back stands for the password that's stored.
   /// </summary>
   public static class MountOptions
   {
      public const string Mask = "********";

      private static readonly string[] Secrets = ["password", "pass", "password2"];

      private static bool IsSecret(string option, out string key)
      {
         var index = option.IndexOf('=');
         key = index < 0 ? "" : option[..index].Trim();

         return index >= 0 && Secrets.Contains(key, StringComparer.OrdinalIgnoreCase);
      }

      /// <summary>The options with the value of every password replaced by the mask.</summary>
      public static string? Masked(string? options)
      {
         if (string.IsNullOrEmpty(options)) return options;

         return string.Join(",", options.Split(',').Select(option => IsSecret(option, out var key) ? $"{key}={Mask}" : option));
      }

      /// <summary>
      /// The options with every masked password replaced by the one of the stored options. A
      /// masked password there's nothing stored for is dropped.
      /// </summary>
      public static string? Restored(string? options, string? stored)
      {
         if (string.IsNullOrEmpty(options)) return options;

         var secrets = (stored ?? "").Split(',')
                                     .Where(option => IsSecret(option, out _))
                                     .GroupBy(option => option[..option.IndexOf('=')].Trim(), StringComparer.OrdinalIgnoreCase)
                                     .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

         var restored = new List<string>();

         foreach (var option in options.Split(','))
         {
            if (IsSecret(option, out var key) && option[(option.IndexOf('=') + 1)..] == Mask)
            {
               if (secrets.TryGetValue(key, out var secret)) restored.Add(secret);
            }
            else
            {
               restored.Add(option);
            }
         }

         return string.Join(",", restored);
      }
   }
}
