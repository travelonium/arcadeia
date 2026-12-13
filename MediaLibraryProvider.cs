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

using System.Collections.Concurrent;
using System.Security.Claims;
using Arcadeia.Configuration;
using Arcadeia.Security;
using Arcadeia.Solr;
using Arcadeia.Users;
using Microsoft.Extensions.Options;

namespace Arcadeia
{
   public class MediaLibraryProvider : IMediaLibraryProvider
   {
      private readonly IServiceProvider _services;
      private readonly ILogger<MediaLibraryProvider> _logger;
      private readonly ILogger<MediaContainer> _containerLogger;
      private readonly IOptionsMonitor<Settings> _settings;
      private readonly IThumbnailsDatabase _thumbnailsDatabase;
      private readonly ISolrIndexFactory _indexes;
      private readonly ISolrCores _cores;
      private readonly IUserStore _users;
      private readonly IRestrictionStore _restrictions;
      private readonly bool _enabled;

      private readonly ConcurrentDictionary<string, IMediaLibrary> _libraries = new(StringComparer.Ordinal);

      // The paths being moved are locked in all the libraries at once, as a folder may be in
      // several of them and the scanner of each is to keep off it meanwhile.
      private readonly PathLocks _locks = new();

      // The cores of the users share one schema, so one of them is set up at a time
      private readonly SemaphoreSlim _schema = new(1, 1);

      public MediaLibraryProvider(IServiceProvider services,
                                  ILogger<MediaLibraryProvider> logger,
                                  ILogger<MediaContainer> containerLogger,
                                  IOptionsMonitor<Settings> settings,
                                  IThumbnailsDatabase thumbnailsDatabase,
                                  ISolrIndexFactory indexes,
                                  ISolrCores cores,
                                  IUserStore users,
                                  IRestrictionStore restrictions)
      {
         _restrictions = restrictions;
         _services = services;
         _logger = logger;
         _containerLogger = containerLogger;
         _settings = settings;
         _thumbnailsDatabase = thumbnailsDatabase;
         _indexes = indexes;
         _cores = cores;
         _users = users;
         _enabled = settings.CurrentValue.Security.Authentication.Enabled;

         // The default library is there whether there are users or not: it's what there was
         // before them, and the first admin takes it over as it is.
         var index = indexes.For(indexes.DefaultCore);

         index.Initialize();

         Default = Open(index, isDefault: true);
         _libraries[index.Core] = Default;

         if (!_enabled) return;

         foreach (var user in users.All.Where(user => user.Core is not null && user.Core != indexes.DefaultCore))
         {
            try
            {
               CreateAsync(user).GetAwaiter().GetResult();
            }
            catch (Exception e)
            {
               _logger.LogError("Failed To Open The Library Of: {}, Because: {}", user.Username, e.Message);
            }
         }

         foreach (var user in users.All) EnsureHome(user);
      }

      public IMediaLibrary Default { get; }

      public IReadOnlyList<IMediaLibrary> All => [.. _libraries.Values];

      public bool Complete => _users.All.All(user => _libraries.ContainsKey(CoreOf(user)));

      private string CoreOf(User user) => user.Core ?? _indexes.DefaultCore;

      private MediaLibrary Open(ISolrIndexService<Models.MediaContainer> index, bool isDefault)
      {
         var core = index.Core;

         return new MediaLibrary(_containerLogger, _services, _settings, _thumbnailsDatabase, index, _locks, () => FoldersOf(core), isDefault);
      }

      private User? OwnerOf(string core)
      {
         if (!_enabled) return null;

         return _users.All.FirstOrDefault(user => CoreOf(user) == core);
      }

      public User? OwnerOf(IMediaLibrary library) => OwnerOf(library.Core);

      public string HomeOf(User user) => Path.Combine(_settings.CurrentValue.Users.HomeRoot, user.Username);

      private void EnsureHome(User user)
      {
         var home = HomeOf(user);

         try
         {
            Directory.CreateDirectory(home);
         }
         catch (Exception e)
         {
            _logger.LogWarning("Failed To Create The Home Folder: {}, Because: {}", home, e.Message);
         }
      }

      /// <summary>
      /// The folders of the library of a core as they are at the moment. The default library has
      /// the ones of the scanner settings as ever, and the library of a user has their home and
      /// what the admins have assigned to them.
      /// </summary>
      private LibraryFolders FoldersOf(string core)
      {
         var settings = _settings.CurrentValue;
         var scanned = new List<string>();
         var watched = new List<string>();

         if (core == _indexes.DefaultCore)
         {
            scanned.AddRange(settings.Scanner.Folders);
            watched.AddRange(settings.Scanner.WatchedFolders);
         }

         if (!_enabled) return new LibraryFolders(null, null, null, scanned, watched);

         var owner = OwnerOf(core);
         var home = owner is null ? null : HomeOf(owner);

         if (owner is not null)
         {
            scanned.AddRange(owner.Folders);
            watched.Add(home!);
         }

         return new LibraryFolders(owner?.Id, home, settings.Users.HomeRoot,
                                   [.. scanned.Distinct(StringComparer.Ordinal)],
                                   [.. watched.Distinct(StringComparer.Ordinal)])
         {
            // Nothing is hidden from the one who has the library there was before the users, so
            // that nothing is ever removed from it for that.
            Hidden = (owner is null || core == _indexes.DefaultCore) ? [] : _restrictions.HiddenFrom(owner)
         };
      }

      public IMediaLibrary? For(ClaimsPrincipal? principal)
      {
         if (!_enabled) return Default;

         var user = principal?.Id() is string id ? _users.Get(id) : null;

         return user is null ? null : For(CoreOf(user));
      }

      public IMediaLibrary? For(string? core)
      {
         return _libraries.TryGetValue(core ?? _indexes.DefaultCore, out var library) ? library : null;
      }

      public async Task<IMediaLibrary> CreateAsync(User user, CancellationToken cancellationToken = default)
      {
         var core = CoreOf(user);

         EnsureHome(user);

         if (_libraries.TryGetValue(core, out var existing)) return existing;

         await _schema.WaitAsync(cancellationToken);

         try
         {
            if (_libraries.TryGetValue(core, out existing)) return existing;

            await _cores.CreateAsync(core, cancellationToken);

            // It's told of the fields the other cores of the users have added to the schema since
            await _cores.ReloadAsync(core, cancellationToken);

            var index = _indexes.For(core);

            index.Initialize();

            var library = Open(index, isDefault: false);

            _libraries[core] = library;

            _logger.LogInformation("Library Opened: {} ({})", user.Username, core);

            return library;
         }
         finally
         {
            _schema.Release();
         }
      }

      public async Task RemoveAsync(User user, CancellationToken cancellationToken = default)
      {
         var core = CoreOf(user);

         // The library there was before the users is kept whatever becomes of who had it
         if (core == _indexes.DefaultCore) return;

         _libraries.TryRemove(core, out _);

         await _cores.RemoveAsync(core, cancellationToken);

         _logger.LogInformation("Library Removed: {} ({})", user.Username, core);
      }
   }
}
