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

using System;
using System.Xml.Linq;
using System.Collections.Generic;

namespace Arcadeia
{
   public interface IMediaLibrary : IMediaContainer
   {
      MediaFile? InsertMediaFile(string path, IProgress<float>? progress = null);
      MediaFolder InsertMediaFolder(string path);
      MediaContainer? UpdateMediaContainer(string? id = null, string? type = null, string? path = null);
      string? GenerateUniqueId(string? path, out bool reused);
      MediaContainerType GetMediaType(string path);
      void ClearCache();
      void ClearCache(string path);
      IDisposable LockPaths(params string[] paths);
      bool IsLocked(string? path);

      /// <summary>The index of the library, which is the core of its user.</summary>
      Solr.ISolrIndexService<Models.MediaContainer> Index { get; }

      /// <summary>The name of the core of the library.</summary>
      string Core { get; }

      /// <summary>The folders of the library as they are at the moment.</summary>
      LibraryFolders Folders { get; }

      /// <summary>Whether a path is in the library, see <see cref="LibraryFolders.Contains"/>.</summary>
      bool Contains(string? path);

      /// <summary>
      /// Whether what's at a path may be changed by whoever asks: anything of the library by one
      /// who's privileged, and what's in the home of the user by anyone else.
      /// </summary>
      bool IsWritable(string? path, bool privileged);

      /// <summary>
      /// What's stored of an id in this library, or null when it isn't of it. It's asked before
      /// anything is made of an id a client gives.
      /// </summary>
      Models.MediaContainer? Find(string? id);

      /// <summary>What the transcription queue knows a video of this library by.</summary>
      string Key(string id);
   }
}