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

using System.Security.Claims;
using Arcadeia.Users;

namespace Arcadeia
{
   /// <summary>
   /// The libraries of the users, each of which has a Solr core of its own. On a public instance
   /// there's the one default library and it's everyone's.
   /// </summary>
   public interface IMediaLibraryProvider
   {
      /// <summary>The library of the default core, which is the one there was before the users.</summary>
      IMediaLibrary Default { get; }

      IReadOnlyList<IMediaLibrary> All { get; }

      /// <summary>
      /// Whether <see cref="All"/> is every library there is. It isn't when the library of a user
      /// couldn't be opened, or on a public instance that has users from when it wasn't one. What
      /// is shared by the libraries, the thumbnails, is never removed for not being in those that
      /// are open while this is false.
      /// </summary>
      bool Complete { get; }

      /// <summary>The library of whoever asks, or null of a user who has none.</summary>
      IMediaLibrary? For(ClaimsPrincipal? principal);

      /// <summary>The library of a core, the default one for null.</summary>
      IMediaLibrary? For(string? core);

      /// <summary>The user a library is of, or null when it's nobody's.</summary>
      User? OwnerOf(IMediaLibrary library);

      /// <summary>The home folder of a user.</summary>
      string HomeOf(User user);

      /// <summary>Creates the core, the home and the library of a user, unless they're there already.</summary>
      Task<IMediaLibrary> CreateAsync(User user, CancellationToken cancellationToken = default);

      /// <summary>
      /// Removes the library of a user and their core. The home folder is left where it is, and
      /// so is the default core whoever it was of.
      /// </summary>
      Task RemoveAsync(User user, CancellationToken cancellationToken = default);
   }
}
